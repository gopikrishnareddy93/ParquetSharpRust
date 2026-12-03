## Summary

<!-- Briefly describe the problem and the changes introduced by this pull request. -->

## Related Issues

<!-- E.g., Closes #123 -->

## Verification

- [ ] `.\build_windows.ps1 verify` / `bash ./build_unix.sh verify` passes (generated C header and P/Invoke bindings are up to date)
- [ ] `cargo fmt --manifest-path rust/Cargo.toml --check` and `cargo clippy` pass with zero warnings
- [ ] Rust unit tests (`cargo test`) and C# xUnit tests (`dotnet test`) pass across target frameworks
- [ ] Public API documentation (`docs/api/`) updated if public C# signatures changed
