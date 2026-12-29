#![forbid(unsafe_op_in_unsafe_fn)]
#![deny(clippy::undocumented_unsafe_blocks)]

use std::alloc::{GlobalAlloc, Layout, System};
use std::sync::atomic::{AtomicI64, Ordering};

mod cancellation;
mod column_writer;
mod error;
mod ffi;
mod geospatial;
mod parquet_file_writer;
mod parquet_reader;
mod schema;
mod variant;
mod writer_properties;

#[cfg(test)]
mod tests;

struct TrackingAllocator;

static CURRENT_BYTES: AtomicI64 = AtomicI64::new(0);
static MAX_BYTES: AtomicI64 = AtomicI64::new(0);

thread_local! {
    static THREAD_ALLOCATED_BYTES: std::cell::Cell<i64> = const { std::cell::Cell::new(0) };
}

#[inline]
pub(crate) fn thread_allocated_bytes() -> i64 {
    THREAD_ALLOCATED_BYTES.try_with(|c| c.get()).unwrap_or(0)
}

#[inline]
fn record_alloc(size: usize) {
    let delta = size as i64;
    let current = CURRENT_BYTES.fetch_add(delta, Ordering::Relaxed) + delta;
    MAX_BYTES.fetch_max(current, Ordering::Relaxed);
    let _ = THREAD_ALLOCATED_BYTES.try_with(|c| c.set(c.get().wrapping_add(delta)));
}

#[inline]
fn record_dealloc(size: usize) {
    CURRENT_BYTES.fetch_sub(size as i64, Ordering::Relaxed);
    let _ = THREAD_ALLOCATED_BYTES.try_with(|c| c.set(c.get().wrapping_sub(size as i64)));
}

// SAFETY: `TrackingAllocator` delegates all allocation, zeroed allocation, deallocation,
// and reallocation invariants directly to `std::alloc::System` while updating lock-free
// atomic and thread-local byte counters without allocating or unwinding.
unsafe impl GlobalAlloc for TrackingAllocator {
    #[inline]
    unsafe fn alloc(&self, layout: Layout) -> *mut u8 {
        // SAFETY: The caller of `GlobalAlloc::alloc` guarantees `layout` has non-zero size.
        let ptr = unsafe { System.alloc(layout) };
        if !ptr.is_null() {
            record_alloc(layout.size());
        }
        ptr
    }

    #[inline]
    unsafe fn alloc_zeroed(&self, layout: Layout) -> *mut u8 {
        // SAFETY: The caller of `GlobalAlloc::alloc_zeroed` guarantees `layout` has non-zero size.
        let ptr = unsafe { System.alloc_zeroed(layout) };
        if !ptr.is_null() {
            record_alloc(layout.size());
        }
        ptr
    }

    #[inline]
    unsafe fn dealloc(&self, ptr: *mut u8, layout: Layout) {
        // SAFETY: The caller of `GlobalAlloc::dealloc` guarantees `ptr` was allocated by this
        // allocator (`System`) with the exact `layout` and has not yet been deallocated.
        unsafe { System.dealloc(ptr, layout) };
        record_dealloc(layout.size());
    }

    #[inline]
    unsafe fn realloc(&self, ptr: *mut u8, layout: Layout, new_size: usize) -> *mut u8 {
        // SAFETY: The caller of `GlobalAlloc::realloc` guarantees `ptr` was allocated by `System`
        // with `layout`, and `new_size` is non-zero and does not overflow `Layout::from_size_align`.
        let new_ptr = unsafe { System.realloc(ptr, layout, new_size) };
        if !new_ptr.is_null() {
            let old_size = layout.size();
            if new_size >= old_size {
                record_alloc(new_size - old_size);
            } else {
                record_dealloc(old_size - new_size);
            }
        }
        new_ptr
    }
}

#[global_allocator]
static ALLOCATOR: TrackingAllocator = TrackingAllocator;

#[unsafe(no_mangle)]
pub extern "C" fn psr_abi_version() -> u32 {
    11
}

#[unsafe(no_mangle)]
pub extern "C" fn psr_memory_bytes_allocated() -> i64 {
    CURRENT_BYTES.load(Ordering::Relaxed).max(0)
}

#[unsafe(no_mangle)]
pub extern "C" fn psr_memory_max_bytes() -> i64 {
    MAX_BYTES
        .load(Ordering::Relaxed)
        .max(CURRENT_BYTES.load(Ordering::Relaxed))
        .max(0)
}

#[unsafe(no_mangle)]
pub extern "C" fn psr_memory_reset_peak() {
    let current = CURRENT_BYTES.load(Ordering::Relaxed).max(0);
    MAX_BYTES.store(current, Ordering::Relaxed);
}
