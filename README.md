# ClickForge

ClickForge is a lightweight Windows desktop auto-clicker built with C# and WPF on .NET 10.

## Features

- Purple and black WPF interface
- Left, right, and middle mouse clicks
- Adjustable click interval in milliseconds
- F6 global start/pause hotkey
- F7 global emergency-stop hotkey
- Click at the current pointer position or a fixed screen coordinate
- Capture the current pointer coordinates
- Optional click-count limit
- Live clicks-per-second and total-click counters
- Settings saved between launches

## Requirements

- Windows 10 or later
- .NET 10 SDK to build from source

## Run from source

Open PowerShell in the repository folder:

```powershell
dotnet run
```

## Publish a standalone Windows executable

```powershell
dotnet publish -c Release -r win-x64 --self-contained true /p:PublishSingleFile=true
```

The executable is generated at:

`bin\Release\net10.0-windows\win-x64\publish\ClickForge.exe`

## Hotkeys

| Key | Action |
| --- | --- |
| F6 | Start or pause clicking |
| F7 | Emergency stop |

Hotkeys are registered while ClickForge is open. If another application has already registered one of these keys, ClickForge displays a warning in its status footer.

Settings are stored in `%APPDATA%\ClickForge\settings.json`.

## Notes

- Fixed coordinates are measured from the primary display's top-left corner.
- Windows may block synthetic input from elevated applications or protected software.
- Use automated clicking only in applications and contexts where it is permitted.
