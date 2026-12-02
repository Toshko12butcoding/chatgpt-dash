# Wave Shift

Wave Shift is a small, original wave-runner arcade game inspired by geometric rhythm platformers. Hold **Space**, **Up**, **W**, or the left mouse button to climb. Release to dive. Slip through the glowing gates, reach the finish, and beat your personal best.

## Play

- Start: Space or click
- Climb: hold Space, Up, W, or left mouse
- Dive: release
- Pause/resume: Escape
- Toggle sound: M
- Restart after a crash: Space or click

The game stores your best completion percentage in `%LOCALAPPDATA%\WaveShift\record.txt`.

## Build

Requires the .NET 10 SDK on Windows:

```powershell
dotnet publish .\WaveShift.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=None -p:DebugSymbols=false -o .\dist
```

The standalone executable is `dist\WaveShift.exe`.

For players, download **WaveShift.exe** from the project's GitHub Releases page. It is a self-contained Windows x64 build and does not need the .NET runtime installed separately.
