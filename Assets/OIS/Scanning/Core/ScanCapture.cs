using System;
using System.Collections.Generic;
using Newtonsoft.Json;

namespace Ois.Rooms.Scanning
{
    [JsonObject(MemberSerialization.OptIn)]
    public sealed class ScanCapture
    {
        public const int CurrentVersion = 1;
        [JsonProperty("schemaVersion", Required = Required.Always)] public int SchemaVersion { get; set; }
        [JsonProperty("captureId", Required = Required.Always)] public string CaptureId { get; set; }
        [JsonProperty("sessionId", Required = Required.Always)] public string SessionId { get; set; }
        [JsonProperty("generation", Required = Required.Always)] public int Generation { get; set; }
        [JsonProperty("sequence", Required = Required.Always)] public long Sequence { get; set; }
        [JsonProperty("timestamp", Required = Required.Always)] public double Timestamp { get; set; }
        [JsonProperty("sourceRevision", Required = Required.Always)] public string SourceRevision { get; set; }
        [JsonProperty("units", Required = Required.Always)] public string Units { get; set; }
        [JsonProperty("coordinateSystem", Required = Required.Always)] public string CoordinateSystem { get; set; }
        [JsonProperty("boundaryKind", Required = Required.Always)] public string BoundaryKind { get; set; }
        [JsonProperty("scaleStatus", Required = Required.Always)] public string ScaleStatus { get; set; }
        [JsonProperty("origin", Required = Required.Always)] public ScanPosition Origin { get; set; }
        [JsonProperty("raw", Required = Required.Always)] public ScanOutline Raw { get; set; }
        [JsonProperty("reviewed")] public ScanReview Reviewed { get; set; }
        [JsonProperty("roomId")] public string RoomId { get; set; }
        [JsonProperty("roomName")] public string RoomName { get; set; }
        [JsonProperty("floorFinish")] public FloorFinish? FloorFinish { get; set; }
        [JsonProperty("openings")] public ScanOpening[] Openings { get; set; }
        [JsonProperty("wallFinishes")] public ScanWallFinish[] WallFinishes { get; set; }
        [JsonProperty("removedSpans")] public ScanRemovedSpan[] RemovedSpans { get; set; }
        [JsonProperty("furniture")] public ScanFurniture[] Furniture { get; set; }
    }

    [JsonObject(MemberSerialization.OptIn)]
    public class ScanPosition
    {
        [JsonProperty("x", Required = Required.Always)] public double X { get; set; }
        [JsonProperty("y", Required = Required.Always)] public double Y { get; set; }
        [JsonProperty("z", Required = Required.Always)] public double Z { get; set; }
    }

    [JsonObject(MemberSerialization.OptIn)]
    public sealed class ScanCorner : ScanPosition
    {
        [JsonProperty("id", Required = Required.Always)] public string Id { get; set; }
    }

    [JsonObject(MemberSerialization.OptIn)]
    public sealed class ScanWall
    {
        [JsonProperty("id", Required = Required.Always)] public string Id { get; set; }
        [JsonProperty("startCornerId", Required = Required.Always)] public string StartCornerId { get; set; }
        [JsonProperty("endCornerId", Required = Required.Always)] public string EndCornerId { get; set; }
        [JsonProperty("measuredLength")] public double? MeasuredLength { get; set; }
    }

    [JsonObject(MemberSerialization.OptIn)]
    public class ScanOutline
    {
        [JsonProperty("height", Required = Required.Always)] public double Height { get; set; }
        [JsonProperty("corners", Required = Required.Always)] public ScanCorner[] Corners { get; set; }
        [JsonProperty("walls", Required = Required.Always)] public ScanWall[] Walls { get; set; }
    }

    [JsonObject(MemberSerialization.OptIn)]
    public sealed class ScanReview : ScanOutline
    {
        [JsonProperty("accepted", Required = Required.Always)] public bool Accepted { get; set; }
        [JsonProperty("method", Required = Required.Always)] public string Method { get; set; }
    }

    [JsonObject(MemberSerialization.OptIn)]
    public sealed class ScanOpening
    {
        [JsonProperty("id", Required = Required.Always)] public string Id { get; set; }
        [JsonProperty("wallId", Required = Required.Always)] public string WallId { get; set; }
        [JsonProperty("kind", Required = Required.Always)] public OpeningKind Kind { get; set; }
        [JsonProperty("offset", Required = Required.Always)] public double Offset { get; set; }
        [JsonProperty("width", Required = Required.Always)] public double Width { get; set; }
        [JsonProperty("height", Required = Required.Always)] public double Height { get; set; }
        [JsonProperty("sill", Required = Required.Always)] public double Sill { get; set; }
        [JsonProperty("atStart", Required = Required.Always)] public bool AtStart { get; set; }
        [JsonProperty("intoRoom", Required = Required.Always)] public bool IntoRoom { get; set; }
    }

    [JsonObject(MemberSerialization.OptIn)]
    public sealed class ScanWallFinish
    {
        [JsonProperty("wallId", Required = Required.Always)] public string WallId { get; set; }
        [JsonProperty("coating", Required = Required.Always)] public WallCoating Coating { get; set; }
        [JsonProperty("trim")] public TrimSpec Trim { get; set; }
    }

    [JsonObject(MemberSerialization.OptIn)]
    public sealed class ScanRemovedSpan
    {
        [JsonProperty("wallId", Required = Required.Always)] public string WallId { get; set; }
        [JsonProperty("start", Required = Required.Always)] public double Start { get; set; }
        [JsonProperty("end", Required = Required.Always)] public double End { get; set; }
    }

    [JsonObject(MemberSerialization.OptIn)]
    public sealed class ScanFurniture
    {
        [JsonProperty("id", Required = Required.Always)] public string Id { get; set; }
        [JsonProperty("accepted", Required = Required.Always)] public bool Accepted { get; set; }
        [JsonProperty("category")] public string Category { get; set; }
        [JsonProperty("catalogueRevision")] public string CatalogueRevision { get; set; }
        [JsonProperty("center", Required = Required.Always)] public ScanPosition Center { get; set; }
        [JsonProperty("headingRadians", Required = Required.Always)] public double HeadingRadians { get; set; }
        [JsonProperty("width", Required = Required.Always)] public double Width { get; set; }
        [JsonProperty("depth", Required = Required.Always)] public double Depth { get; set; }
        [JsonProperty("height", Required = Required.Always)] public double Height { get; set; }
        [JsonProperty("locked")] public bool Locked { get; set; }
        [JsonProperty("slotColours")] public Dictionary<string, string> SlotColours { get; set; }
        [JsonProperty("mount")] public ScanFurnitureMount Mount { get; set; }
        [JsonProperty("support")] public ScanFurnitureSupport Support { get; set; }
        [JsonProperty("bottomHeight")] public double BottomHeight { get; set; }
    }

    [JsonObject(MemberSerialization.OptIn)]
    public sealed class ScanFurnitureMount
    {
        [JsonProperty("wallId", Required = Required.Always)] public string WallId { get; set; }
        [JsonProperty("offset", Required = Required.Always)] public double Offset { get; set; }
        [JsonProperty("elevation", Required = Required.Always)] public double Elevation { get; set; }
    }

    [JsonObject(MemberSerialization.OptIn)]
    public sealed class ScanFurnitureSupport
    {
        [JsonProperty("itemId", Required = Required.Always)] public string ItemId { get; set; }
        [JsonProperty("surfaceIndex", Required = Required.Always)] public int SurfaceIndex { get; set; }
        [JsonProperty("elevation", Required = Required.Always)] public double Elevation { get; set; }
    }
}
