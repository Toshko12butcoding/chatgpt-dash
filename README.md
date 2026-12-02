# ChatGPT Dash

ChatGPT Dash is a small Windows rhythm platformer with a built-in level editor. It includes four movement modes (Wave, Cube, Ship, and Spider), color triggers, player icon and trail customization, five main levels, and import/export for shareable level files.

## Downloads

Download the Windows app and the main level pack from the [GitHub Releases page](https://github.com/Toshko12butcoding/chatgpt-dash/releases/latest). The app also has a **Download Main Levels** button. Main level files are JSON files with the `.cgdash.json` extension.

## Make and share a level

1. Choose **Create a Level** or **New Level**.
2. Select a tool, then click in the editor to add blocks, spikes, gates, color triggers, or mode portals. Drag objects to move them; right-click or select and press Delete to remove them.
3. Use **Start** to cycle the starting mode and **Length − / +** to adjust the level size. The nine toolbar tools are also mapped to keys 1–9.
4. Choose **Playtest** or press F5. Save with **Save** or Ctrl+S.
5. Send the saved `.cgdash.json` file to someone else. They can choose **Open a Level File**, then edit, play, or save a copy.

The editor can open a level file from any folder. Custom levels are also listed in the library after they are saved.

## Controls

- **Wave:** hold Space, Up, W, or the mouse button to rise; release to descend. The direction switches are perpendicular (90 degrees).
- **Cube:** use the same controls to jump.
- **Ship:** hold to thrust upward; release to fall.
- **Spider:** press to flip between floor and ceiling.
- **Escape:** pause while playing.
- **After clearing a main level:** choose **Next Level** or press N; choose **Main Menu** or press Escape.
- **Level library:** browse levels with the left/right arrow buttons, Left/Right keys, or the mouse wheel.

## Level files

The `.cgdash.json` format is documented in [LEVEL_FORMAT.md](LEVEL_FORMAT.md). It is plain text JSON, so a level can be shared or edited with a text editor. Keep `schemaVersion` at `1` for this app version.

## Build from source

The source targets .NET 10 Windows Forms and can be published as a self-contained Windows x64 app with the main levels embedded in the executable:

```powershell
dotnet publish .\WaveShift.csproj --configuration Release --runtime win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true
```

Main level JSON files under `Levels/` are embedded in the executable, so downloading the EXE alone includes the main levels. The separate level pack is for sharing or importing the files into the editor.

