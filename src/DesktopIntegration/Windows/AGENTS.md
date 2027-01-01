# Windows desktop integration

Notes for changing the code in this directory. See [_Namespace.md](_Namespace.md) for how it works.

## Changing the stub template

[stub.template.cs](stub.template.cs) is not compiled as part of this project. It is embedded as a resource and compiled on the user's machine by [StubBuilder](StubBuilder.cs). This has a few consequences:

- **Set `_templateLastChanged` in `StubBuilder` to the current time whenever you change the template.** Existing stubs are only replaced if they are older than this. Without it, users keep their old stubs.
- The template can only use the .NET Framework 4 assemblies listed in `StubBuilder`, even when Zero Install itself is running on a newer version of .NET.
- Compiler errors in the template do not break the build. They only show up when a stub is generated, so run the unit tests for `StubBuilder`.
