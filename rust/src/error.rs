use std::fmt::{self, Display};

use parquet::errors::ParquetError;

#[derive(Debug)]
pub(crate) enum Error {
    Argument(String),
    State(String),
    Parquet(ParquetError),
}

pub(crate) type Result<T> = std::result::Result<T, Error>;

impl Display for Error {
    fn fmt(&self, f: &mut fmt::Formatter<'_>) -> fmt::Result {
        match self {
            Self::Argument(message) | Self::State(message) => f.write_str(message),
            Self::Parquet(error) => Display::fmt(error, f),
        }
    }
}

impl From<ParquetError> for Error {
    fn from(error: ParquetError) -> Self {
        Self::Parquet(error)
    }
}
