# Scan geometry regression fixtures

The `captures` files are synthetic inputs to the v1 contract in `docs/scanning/DATA-CONTRACT.md`. No camera recordings, private saves or physical accuracy claims are included.

Run the focused C# source checks from the repository root:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File Tools/ScanFixtures/check.ps1 -CompileOnly
```

`check.ps1` uses the existing Unity installation's C# compiler, .NET reference pack, Newtonsoft assembly and NUnit assembly. It compiles the actual existing domain, scanning core and `Scan*.cs` tests. It never launches Unity or restores packages. Output and isolated save stores use unique temporary directories that are checked before cleanup. Without `-CompileOnly`, it also attempts to execute the focused assertions using the installed standalone .NET runtime.

Run `Ois.Rooms.Tests.ScanGeometryTests` and `Ois.Rooms.Tests.ScanImportTests` in Unity Test Runner. Tests cover the numerical defects, invalid input, arbitrary headings, dimensions, canonical winding and corner order, wall/opening/finish/gap associations, reflected room-local furniture, stable identities, raw/reviewed provenance, support data and isolated save/edit/reopen compatibility.

```powershell
node Tools/ScanFixtures/verify-fixtures.mjs
```

The independent JavaScript audit checks fixture identities, expected areas, concave angle sums and reversal associations. It audits data, not C# execution. `generate.mjs` regenerates the synthetic payloads deterministically.
