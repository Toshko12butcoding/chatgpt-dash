# ChatGPT Dash level format

A level is a UTF-8 JSON file saved with the `.cgdash.json` extension. Import it from **Open a Level File** in the app. Imported levels can be played, edited, and saved again.

```json
{
  "schemaVersion": 1,
  "name": "My Level",
  "creator": "Player",
  "length": 6200,
  "startMode": "Wave",
  "startY": 400,
  "backgroundColor": "#0B1022",
  "trailColor": "#38DFFF",
  "objects": [
    { "type": "Block", "x": 800, "y": 660, "width": 72, "height": 72, "value": "" },
    { "type": "Spike", "x": 1200, "y": 660, "width": 58, "height": 52, "value": "" },
    { "type": "Gate", "x": 1600, "y": 400, "width": 68, "height": 290, "value": "" },
    { "type": "ColorTrigger", "x": 2000, "y": 400, "width": 44, "height": 140, "value": "#FF53CE" },
    { "type": "ModePortal", "x": 2400, "y": 400, "width": 48, "height": 150, "value": "Ship" }
  ]
}
```

## Fields

- `schemaVersion`: currently `1`.
- `name`: level title (up to 60 characters).
- `creator`: displayed author name (up to 40 characters).
- `length`: world length in units; supported range is 1,800–30,000.
- `startMode`: `Wave`, `Cube`, `Ship`, or `Spider`.
- `startY`: starting vertical position, from 100 (near ceiling) to 700 (near floor).
- `backgroundColor` and `trailColor`: HTML colors such as `#38DFFF`.
- `objects`: list of placed level objects. Coordinates are world units; X increases toward the finish and Y runs from 0 at the top to 800 at the bottom.

Object `type` values are `Block`, `Spike`, `Gate`, `ColorTrigger`, and `ModePortal`. A color trigger changes the trail to its `value` color when reached. A mode portal changes the movement mode to the mode named by its `value` (`Wave`, `Cube`, `Ship`, or `Spider`).
