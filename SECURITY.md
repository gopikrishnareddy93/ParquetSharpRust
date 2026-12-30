# Security Policy

## Supported Versions

Security fixes are released in the latest minor/patch version on `main`.

| Version | Supported |
| :--- | :--- |
| `0.11.x` | :white_check_mark: |
| `< 0.11.0` | :x: |

## Reporting a Vulnerability

Please **do not** report security vulnerabilities through public GitHub issues, discussions, or pull requests.

Instead, report vulnerabilities privately via **[GitHub Private Vulnerability Reporting](https://github.com/gopikrishnareddy93/ParquetSharpRust/security/advisories/new)**.

When reporting a vulnerability, please include:

- A description of the issue and its potential impact (for example: memory safety across the C ABI boundary, malformed Parquet/Variant/WKB input handling, or Parquet Modular Encryption).
- Steps or a minimal reproducer (C# or Rust test case, or sample Parquet file) to trigger the issue.
- Affected [runtime identifiers](README.md#platform-support) and .NET target frameworks (`net8.0`, `net10.0`, `net11.0`).

We will acknowledge receipt as quickly as possible, investigate the issue, and coordinate a fix and release before public disclosure.
