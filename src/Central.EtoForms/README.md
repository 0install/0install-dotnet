# ZeroInstall.Central.EtoForms

Cross-platform main graphical user interface for Zero Install ("Central"), based on [Eto.Forms](https://github.com/picoe/Eto). Used for discovering and installing new applications, managing and launching installed applications, etc.

[Zero Install](https://0install.net/) is a decentralized cross-platform software installation system. This package is part of the [.NET implementation](https://github.com/0install/0install-dotnet) of Zero Install.

This library contains no Eto.Forms platform backend. Reference the appropriate `Eto.Platform.*` package in your application, start an Eto.Forms `Application` and show a `MainForm`. Central runs commands in a separate process; set `CommandUtils.ExecutableName` to the name of an executable that passes a `GuiCommandHandler` from `ZeroInstall.Commands.EtoForms` to `ProgramUtils.Run()`.
