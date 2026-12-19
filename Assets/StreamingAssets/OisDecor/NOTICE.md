# OIS additive decor

Original procedural geometry and embedded PBR maps authored for this project in
`Tools/Decor/prepare-decor.py` (current shelf v2.1), `prepare-decor-v2.py`
(frozen v2) and `prepare-decor-v1.py` (frozen v1).
No external meshes, textures, trademark artwork or downloaded imagery are included.
Use follows the project's original asset terms, `LicenseRef-OIS-Original-Project`.

The `.model` files contain glTF2 binary data; `.preview` files contain PNG data.
Their separate manifest records canonical metre dimensions, exact SHA256 values,
material slots and mounting/support metadata. Previews are CPU renders of the
actual exported GLB geometry, interpolated normals, UVs and embedded maps.
They contain no separate artwork or substitute models. The existing439 catalogue payload
and its accepted release index are unchanged.

`existing-shelf-support.json` is additive metadata for two exact existing original
OIS shelf revisions. Only apply it when the ID/version/model digest all match.
The corresponding geometry and previews remain in their pinned catalogue source.

`manifest-1.0.0.json` freezes the original six entry objects. The current manifest's
`entries` are the six current versions (five v2 plus the repaired shelf v2.1);
`archivedEntries` retain the original six v1 exact saved revisions and the exact
old shelf v2 revision. `manifest-2.0.0.json` freezes the preceding manifest.
Keep all versioned payloads. Archived revisions belong in
exact revision lookup only; the material/furniture picker uses current entries.
Canonical dimensions, bounds, supports, solids and mounting fields are identical
between versions. Old `.model`/`.preview` bytes have not been rewritten.
