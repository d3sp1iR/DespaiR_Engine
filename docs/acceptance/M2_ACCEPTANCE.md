# M2 acceptance record

**Status:** accepted

The Windows x64 visual acceptance was completed by the user after the M2 editor workflow was implemented.

## Accepted scenario

- Hub opens the project.
- Editor displays the isometric scene and Palette.
- Tile painting works, including a continuous stroke.
- A complete paint stroke is reverted by one Undo and restored by Redo.
- `Shift+ЛКМ` creates an entity.
- Entities can be selected and moved with the mouse.
- Inspector position editing works.
- Delete and Undo work for entities.
- `Ctrl+S` saves the scene.
- Reopening the project preserves tiles, entities and positions.
- Closing with unsaved changes shows the confirmation dialog.
- Cancel keeps the editor and changes open.
- Save and close saves before exiting.
- Close without saving discards unsaved changes.

## Automated verification

```text
dotnet build DespaiR.sln --no-restore
Build succeeded — 0 warnings, 0 errors

dotnet test DespaiR.sln --no-build
Core: 38/38 passed
Distribution: 12/12 passed
```

## Implementation control points

```text
addac1c feat(m2): complete interactive scene editor workflow
5439779 feat(m2): add tile map painting and serialization
d024ed6 fix(m2): preserve entity selection while painting
27a9189 fix(m2): constrain painting to scene map
```

This record intentionally does not include or modify the parallel M5/M5.1 worktree changes.
