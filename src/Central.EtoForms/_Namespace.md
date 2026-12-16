---
uid: ZeroInstall.Central.EtoForms
summary: Cross-platform Eto.Forms-based main GUI for Zero Install, for discovering and installing new applications, managing and launching installed applications, etc..
---
> [!NOTE]
> NuGet package: [ZeroInstall.Central.EtoForms](https://www.nuget.org/packages/ZeroInstall.Central.EtoForms/)

Show a <xref:ZeroInstall.Central.EtoForms.MainForm> inside a running Eto.Forms application. This library contains no Eto.Forms platform backend; reference the appropriate `Eto.Platform.*` package in your application.

Central runs commands such as `add` or `update` in a separate process. Set <xref:ZeroInstall.Commands.EtoForms.CommandUtils.ExecutableName> to an executable that runs them with a <xref:ZeroInstall.Commands.EtoForms.GuiCommandHandler>.
