#if UNITY_EDITOR
// Bounded Editor desktop diagnostic; not a physical-phone acceptance result.
using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Ois.Rooms;

namespace Ois.RoomPreview.Editor
{
static class FurnitureOccupancyBakeDiagnostics
{
    public static void Run(string resource,string reportPath)
    {
        FurnitureOccupancyGeometry.Clear();
        FurnitureSupportProxy.Clear();
        var load = Stopwatch.StartNew();
        using (var file = File.OpenRead(resource))
        using (var gzip = new GZipStream(file,CompressionMode.Decompress)) FurnitureOccupancyProfiles.InstallProfiles(gzip);
        long loadMs = load.ElapsedMilliseconds;
        var models = new[] {
            "ois.design.chaise-return-sofa@0.7.0#092f78a0d5ee57148beffe6a60d822d6081581a6f7dac15a3dbf8c30edd226bd",
            "ois.design.curved-seven-sofa@0.7.0#ee3f79ad7b666e92f4ea9e9fe59f96f4076ad5a033f90952e9a3742cc0b97de5",
            "ois.design.office-grid-bookcase@0.7.0#93dac20c66125b3d4c5aa0adea491e282301f314c2f51cc5602ebaabe601d802" };
        var output = new JArray();
        foreach (string revision in models)
        {
            if (!FurnitureOccupancyGeometry.TryGet(revision,out var geometry)) throw new InvalidDataException(revision);
            var prepare = Stopwatch.StartNew(); geometry.Prepare(); long prepareMs = prepare.ElapsedMilliseconds;
            var fixedPose = new OccupiedPose(geometry,default,0,0);
            var small = new OccupancyGeometry("diagnostic-table","",new[] { new OccupancyRegion(-.15,.15,-.15,.15,0,.52) });
            var queries = Enumerable.Range(0,4096).Select(i => new OccupiedPose(small,
                new PlanPoint((i % 64 - 32) * .05,(i / 64 - 32) * .04),0,(i * 13) % 360)).ToArray();
            foreach (var query in queries) FurnitureOccupancyGeometry.Intersects(fixedPose,query);
            var timer = Stopwatch.StartNew(); int collisions = 0;
            long allocations = GC.GetAllocatedBytesForCurrentThread();
            foreach (var query in queries) if (FurnitureOccupancyGeometry.Intersects(fixedPose,query)) collisions++;
            timer.Stop(); allocations = GC.GetAllocatedBytesForCurrentThread() - allocations;
            var samples = new double[queries.Length];
            for (int i = 0; i < queries.Length; i++)
            {
                long before = Stopwatch.GetTimestamp(); FurnitureOccupancyGeometry.Intersects(fixedPose,queries[i]);
                samples[i] = (Stopwatch.GetTimestamp() - before) * 1000000d / Stopwatch.Frequency;
            }
            Array.Sort(samples);
            FurnitureOccupancyGeometry.Raycast(fixedPose,new GeometryPoint3(0,3,0),new GeometryPoint3(0,-1,0),out _);
            var rayTimer = Stopwatch.StartNew(); long rayAllocations = GC.GetAllocatedBytesForCurrentThread();
            foreach (var query in queries) FurnitureOccupancyGeometry.Raycast(fixedPose,new GeometryPoint3(query.Center.X,3,query.Center.Z),new GeometryPoint3(0,-1,0),out _);
            rayTimer.Stop(); rayAllocations = GC.GetAllocatedBytesForCurrentThread() - rayAllocations;
            output.Add(new JObject { ["revision"] = revision,["regions"] = geometry.Regions.Count,["prepareMilliseconds"] = prepareMs,
                ["collisionQueries"] = queries.Length,["collisions"] = collisions,["collisionMilliseconds"] = timer.Elapsed.TotalMilliseconds,
                ["collisionAllocatedBytes"] = allocations,["collisionP50Microseconds"] = samples[samples.Length / 2],
                ["collisionP95Microseconds"] = samples[(int)(samples.Length * .95)],["collisionMaxMicroseconds"] = samples[samples.Length - 1],
                ["raycastMilliseconds"] = rayTimer.Elapsed.TotalMilliseconds,["raycastAllocatedBytes"] = rayAllocations });
        }
        var result = new JObject { ["environment"] = "Unity Editor desktop pure-geometry diagnostic; no physical-phone or GPU performance claim",
            ["profileLoadMilliseconds"] = loadMs,["models"] = output };
        File.WriteAllText(reportPath,result.ToString(Formatting.Indented) + "\n"); Console.WriteLine(result.ToString(Formatting.Indented));
    }
}

}
#endif
