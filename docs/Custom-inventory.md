<a id="add-a-new-design-to-the-library"></a>
<a id="prepare-a-new-catalogue-item"></a>

# Add your own 3D furniture to OIS

[← Guide](Guide.md) · [Try the example files](examples/oak-table/) · [Include the object in a build](Model-import.md)

**Use a GLB for the 3D object and a PNG for its picture.** A small JSON file tells OIS what to call it and where it can go. The example below adds **Oak side table** to **+ Add** in Unity.

## Prepare your model and picture

![The oak side table and the three files needed to make a new card](images/inventory/object-files.png)

- Work in a copy of the [Unity project](Setup.md#open-the-source-in-unity). Run the furniture setup there once. Close Unity before changing the catalogue.
- Copy [oak-table](examples/oak-table/) to a folder called `my-object` beside `Assets`. To try the table first, leave those three files as they are.
- For your own chair, export it as **glTF Binary (.glb)** and replace `model.glb`. Embed the textures. Apply transforms and triangulate the faces before exporting.
- Use metres. Centre the footprint on X and Z. Put the bottom at Y = 0 with Y pointing up. For a wall object, face the back toward +Z.
- Render the chair on a plain background. Save the square picture as `preview.png` at **512 × 512 pixels**.

<details>
<summary>Export settings for the example importer</summary>

- Export one static scene. Apply location, rotation and scale to the mesh so its node uses the identity transform. Keep mesh nodes at the top level.
- Use triangles and standard materials with embedded PNG or JPEG textures. Exclude cameras, lights, animation and compression extensions.
- If the helper rejects the file, open it in your modelling program, fix the export settings and export it again.

</details>

## Set the name and search terms

![The Unity card shows the PNG, the name from object.json and the width measured from the GLB.](images/inventory/card-fields.png)

**Trying the table?** Keep its JSON and [go to registration](#add-the-card-to-the-unity-project).

For a chair, **replace all of** `my-object/object.json` with the following. Change the name, search terms, source and licence to match your model.

```json
{
  "id": "ois.decor.reading-chair",
  "version": "1.0.0",
  "name": "Reading chair",
  "category": "chairs",
  "subtype": "armchair",
  "rooms": ["living", "bedroom"],
  "aliases": ["lounge chair"],
  "licence": "Replace with the licence for your model and textures",
  "source": "my-object/model.glb"
}
```

- Give each design a new ID starting with `ois.decor.`. Use lowercase letters and hyphens after the prefix.
- **name** appears on the card. **aliases** lets someone find it by another name.
- For a colour control, add `"slots": ["Fabric"],` before `"source"`. Replace `Fabric` with the exact material name in your GLB. Leave the list empty for a fixed finish.

## Set where other objects can go

![The tabletop is a support surface. Three solid boxes mark the two sides and the top. The space below stays open.](images/inventory/table-placement.png)

- For a simple floor object, start with the chair settings above. OIS uses the full outer box for collisions.
- For a table, use [the table’s JSON](examples/oak-table/object.json). Each **solid** marks one occupied box. **supportSurfaces** marks where another object can rest.
- For a wall shelf, [set the mounting height and usable area](Model-import.md#mount-a-shelf-on-a-wall).

## Add the card to the Unity project

Run these commands in the project folder with the Python environment from [setup](Setup.md#open-the-source-in-unity) active. On Windows, activate it with `.\.venv\Scripts\Activate.ps1`. On Mac, use `source .venv/bin/activate`.

```sh
python -m pip install Pillow==12.3.0 numpy==2.3.5
python docs/examples/add_object.py my-object
```

- Open `my-object/entry.json`. Check the name and dimensions in metres. A seat that's 50 cm wide should be about `0.50` wide.
- If the size is wrong, correct the export scale in your modelling program. Export again, move the outdated `entry.json` out of the folder and rerun the preview command.
- Run the next two commands to add the object and compare the copied files with your originals.

```sh
python docs/examples/add_object.py my-object --register
python docs/examples/add_object.py my-object --check
```

![The output folder contains the model, preview and manifest. The second copy of the list is in Resources.](images/inventory/object-output.png)

- The [import helper](examples/add_object.py) copies the GLB as `.model` and the PNG as `.preview`. Both use the same ID and version.
- It adds the card to `Assets/StreamingAssets/OisDecor/manifest.json` and copies the list to `Assets/Resources/OisDecorCatalogue.json`.
- Keep the originals outside `Assets/StreamingAssets/OisFurniture/`. The furniture setup command replaces that folder.

## Find your object in a room

- Open **Assets → OIS → Scenes → MeasuredRoom** in Unity **6000.6.5f1**. Press **Play** and open a room.

![In Unity, open Add, search by name and tap the Oak side table card.](images/inventory/find-table.png)

- Tap **+ Add**. Type `Reading chair` or, for the example, `Oak side table`.
- Tap the card. Check the size and direction in **3D**. Choose **Back to furniture** and close the panel.

![The selected oak side table, its dimensions and the placed table beside the sofa after closing the tools.](images/inventory/see-table.png)

The sample table measures 60 cm wide, 35 cm deep and 45 cm high.

## Check the saved room

- Choose **… → Save**, then return to **Projects**.
- Open the saved room. Check that the table appears in the project picture and in its original position in **3D**.

![The menu, saved project card and reopened room with the table circled.](images/inventory/reopen-table.png)

[Include your new card in a Windows or iPhone build](Model-import.md#build-with-the-extra-object) before distributing the app. The current build checks expect six extra objects.

<a id="match-something-you-own"></a>
<a id="fit-a-shelf-into-a-60-cm-gap"></a>
<a id="resize-a-90-cm-shelf-to-60-cm"></a>

[Resize an existing piece in one room](Resize-furniture.md)
