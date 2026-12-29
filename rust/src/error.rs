use std::fmt::{self, Display};

use parquet::errors::ParquetError;

#[derive(Debug)]
pub(crate) enum Error {
    Argument(String),
    State(String),
    Parquet(ParquetError),
    Canceled,
}

pub(crate) type Result<T> = std::result::Result<T, Error>;

impl Display for Error {
    fn fmt(&self, f: &mut fmt::Formatter<'_>) -> fmt::Result {
        match self {
            Self::Argument(message) | Self::State(message) => f.write_str(message),
            Self::Parquet(error) => Display::fmt(error, f),
            Self::Canceled => f.write_str("operation canceled"),
        }
    }
}

impl From<ParquetError> for Error {
    fn from(error: ParquetError) -> Self {
        Self::Parquet(error)
    }
}
