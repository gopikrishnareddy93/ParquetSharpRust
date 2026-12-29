use std::cell::Cell;
use std::sync::atomic::{AtomicU8, Ordering};

use parquet::errors::ParquetError;

use crate::error::{Error, Result};

thread_local! {
    static ACTIVE: Cell<*const Cancellation> = const { Cell::new(std::ptr::null()) };
}

struct Cancellation {
    flag: *const AtomicU8,
    observed: Cell<bool>,
}

struct Scope(*const Cancellation);

impl Drop for Scope {
    fn drop(&mut self) {
        ACTIVE.set(self.0);
    }
}

// SAFETY: A non-null flag must point to atomic byte storage for the duration of the call.
pub(crate) unsafe fn scoped<T>(
    flag: *const u8,
    operation: impl FnOnce() -> Result<T>,
) -> Result<T> {
    // Isolate reentrant calls on the same thread, including calls with no token.
    if flag.is_null() {
        if ACTIVE.get().is_null() {
            return operation();
        }
        let _scope = Scope(ACTIVE.replace(std::ptr::null()));
        return operation();
    }
    let cancellation = Cancellation {
        flag: flag.cast(),
        observed: Cell::new(false),
    };
    let _scope = Scope(ACTIVE.replace(&cancellation));
    let result = operation();
    if result.is_err() && cancellation.observed.get() {
        return Err(Error::Canceled);
    }
    result
}

#[inline]
pub(crate) fn check() -> parquet::errors::Result<()> {
    // SAFETY: `scoped` installs its local cancellation state for this thread and restores it
    // on exit or unwind; the caller keeps the atomic byte alive throughout the scope.
    let Some(cancellation) = (unsafe { ACTIVE.get().as_ref() }) else {
        return Ok(());
    };
    // SAFETY: Only scopes with a non-null, live atomic flag install cancellation state.
    if unsafe { (*cancellation.flag).load(Ordering::Relaxed) } != 0 {
        cancellation.observed.set(true);
        return Err(ParquetError::General("operation canceled".into()));
    }
    Ok(())
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn restores_outer_cancellation_after_reentrant_calls() {
        let flag = AtomicU8::new(1);
        // SAFETY: `flag` stays alive throughout the outer call; the nested call has no flag.
        let result = unsafe {
            scoped(flag.as_ptr(), || {
                scoped(std::ptr::null(), || check().map_err(Error::from))?;
                check()?;
                Ok(())
            })
        };
        assert!(matches!(result, Err(Error::Canceled)));
        assert!(check().is_ok());
    }
}
