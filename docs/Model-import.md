<a id="turn-a-glb-into-a-furniture-card"></a>
<a id="developer-instructions"></a>

# Check placement and build with a new object

[← Add your GLB and PNG](Custom-inventory.md) · [Open the Unity project](Setup.md#open-the-source-in-unity)

## Mount a shelf on a wall

![A shelf 60 cm wide with the depth and thickness marked](images/inventory/shelf-and-copy.png)

For a shelf 60 cm wide, 25 cm deep and 5 cm thick, add these fields inside `object.json` before registration. Put a comma after the preceding field.

```json
"wallMounted": true,
"mountHeightRequired": false,
"mountElevation": 1.15,
"mountHeightReference": 0.05,
"supportSurfaces": [
  {"minX": -0.285, "maxX": 0.285, "minZ": -0.11, "maxZ": 0.11, "height": 0.05}
]
```

- **mountElevation** puts the bottom 1.15 m above the floor. Adding the 0.05 m reference gives a displayed top height of 1.20 m.
- **supportSurfaces** leaves a 1.5 cm margin at each edge. Set it to `[]` if nothing should rest on the object.
- For a floor item, set both mounting flags to `false` and both heights to `0`.

## Let objects fit under a table

![The top and two sides block other furniture. The space between the sides stays open.](images/inventory/table-placement.png)

- Copy the [three boxes in the table example](examples/oak-table/object.json). Each box has X and Z limits, a bottom and a top in metres.
- Use the model’s local coordinates. Unity reverses the GLB’s X axis. For a box from 0.24 to 0.27 on X in the GLB, use −0.27 to −0.24 in OIS.
- Use `"solids": null` for the default outer box. An empty list of solids fails placement.
- Try placing a small vase on the top and moving another piece against a side. Neither should pass through a board.

## Build with the extra object

![Files to check before building. Both catalogue copies must contain the new entry.](images/inventory/object-output.png)

The project checks for six active objects and seven archived revisions. A new object can appear in Play mode and still fail the build. The [example patch](examples/extra-object.patch) covers **one extra object** in a clean copy of this release.

- [Register the object](Custom-inventory.md#add-the-card-to-the-unity-project) first. Check the picture, scale, placement and rights to distribute the files.
- Close Unity. Run the following from the project root. Replace `my-object` with your input folder. If the patch check fails, stop and compare your files with the patch.
- The last command applies the changes to the two validators and two tests in **your copy**. Review them with `git diff`.

```sh
python docs/examples/add_object.py my-object --check
git apply --check docs/examples/extra-object.patch
git apply docs/examples/extra-object.patch
```

- Copy the reviewed `my-object/entry.json` to `Tools/Decor/approved-object.json`.
- Create the report folder and run the file checks.

```sh
python -c "from pathlib import Path; Path('docs/editor-redesign/decor').mkdir(parents=True, exist_ok=True)"
python Tools/Decor/verify-prepared-decor.py
```

- The checks compare the new files with the approved entry. The six existing objects still have to match their saved versions. Leave the 439 standard furniture entries unchanged.
- Reopen Unity. Keep the new `.meta` files that Unity creates alongside the model and preview.
- In **Window → General → Test Runner**, run **PreparedDecorDomainTests** in Edit Mode. Run **DecorWorkflowTests** and **CatalogueImportTests** in Play Mode.
- Check the card, placement and saved room again in your new build. For iPhone, [export the project and install the custom build](Setup.md#run-on-iphone).

![The new table selected in Unity, its measurements and the finished room.](images/inventory/see-table.png)

## Fix a missing card or picture

![The card picture comes from preview.png. The label comes from object.json.](images/inventory/card-fields.png)

- **Nothing appears in search.** Clear filters. Check that `Assets/Resources/OisFurnitureCatalogue.json` exists. The loader needs the base library before it reads custom objects.
- **A picture appears but the object is invisible.** Check the GLB's main scene, embedded textures and scale. Run the helper with `--check` to compare the files.
- **The card vanished after regeneration.** The stock décor generator replaces the active list. Keep the source folder and reapply the addition to the stock copy.
- **A saved room needs the old model.** Keep its files and move its old entry to `archivedEntries` before changing the version. Saved rooms look up the ID, version and model hash. A second addition or new archive also needs a corresponding update to the release checks.
