# Furniture collision profiles

The project includes Assets/Resources/OisFurnitureOccupancy.bytes. Regenerate only after changing the catalogue or geometry algorithm. After hydration, run the Unity batch editor with the following arguments and absolute input paths.

    -executeMethod Ois.RoomPreview.Editor.FurnitureOccupancyBake.Bake --burst-disable-compilation --ois-occupancy-index=PATH --ois-occupancy-payload=DIR

Use Assets/Resources/OisFurnitureCatalogue.json for PATH and Assets/StreamingAssets/OisFurniture for DIR. Verify the result with PhoneEditingGeometryTests.
