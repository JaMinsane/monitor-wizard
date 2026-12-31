# Monitor Wizard

> Este documento también está disponible en el lenguaje [Español](README.es.md).

Monitor Wizard cambia todos tus monitores de una computadora a otra a la vez, modificando la entrada que muestra cada uno. Se ejecuta en la PC con Windows y no necesitas instalar nada en la otra computadora.

Monitor Wizard moves all your monitors between two computers at once by changing the input each one shows. It runs on the Windows PC, and the other computer needs nothing installed.

<img width="1792" height="1072" alt="image" src="https://github.com/user-attachments/assets/04e995c3-945a-4860-b290-5ffd469a20d6" />

<img width="1786" height="1190" alt="image" src="https://github.com/user-attachments/assets/fc87f0de-af89-4694-a309-d5d9ce7c3c42" />

## Features

- Switch every monitor from the app, the tray icon or with `Ctrl+Alt+F12`.
- **Auto Switch:** the monitors follow your USB switch when a shared device, such as a microphone, connects or disconnects.
- Adjust brightness, contrast, sharpness and input of each monitor.
- English and Spanish.

## Requirements

- Windows 10 version 1809 or later, 64-bit (x64).
- Monitors connected to both computers, with DDC/CI enabled in their menu.
- A USB switch, only for Auto Switch.

## Install

Download one of these from [Releases](https://github.com/JaMinsane/monitor-wizard/releases):

- `MonitorWizard-x.y.z-setup.exe`: installer. It needs no administrator rights.
- `MonitorWizard-x.y.z-portable.zip`: extract the folder and open `MonitorWizard.exe`.

The app is not signed yet, so Windows may show a warning. If you trust the download, choose **More info > Run anyway**. PCs with Smart App Control turned on may block it.

Closing the window keeps the app in the tray. To quit, right-click its icon and choose **Exit**.

Settings and logs are stored in `%LOCALAPPDATA%\MonitorWizard`. Uninstalling keeps them; delete that folder to remove them.

## First steps

1. In **Settings**, name both computers and check which input each one uses on each monitor.
2. For Auto Switch, choose a device plugged into your USB switch.

<img width="1786" height="656" alt="image" src="https://github.com/user-attachments/assets/0ced1977-f411-4be0-b262-cab99d67af3e" />

## Build

You need Windows and the [.NET 10 SDK](https://dotnet.microsoft.com/download).

```powershell
dotnet build MonitorWizard.csproj -p:Platform=x64 -p:WindowsPackageType=None
```

In VS Code, press `F5`.

To create the installer and the ZIP in `artifacts\release`:

```powershell
winget install JRSoftware.InnoSetup
```

```powershell
powershell -ExecutionPolicy Bypass -File installer\build.ps1
```

## Contributing

DDC/CI support varies between monitors. If one of yours does not work well, please [open an issue](https://github.com/JaMinsane/monitor-wizard/issues/new) with:

- The monitor model and how it is connected to each computer.
- What you expected and what happened.
- The debug log, if you can: **Settings > Diagnostics > Open folder**.

Every pull request is welcome. For large changes, open an issue first so we can discuss the idea.

## License

[MIT](LICENSE) © 2026 James Jaramillo
