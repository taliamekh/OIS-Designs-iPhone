using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using Newtonsoft.Json.Linq;
using Ois.Rooms;
using UnityEngine;

namespace Ois.RoomPreview
{
    internal static class HouseFixture
    {
        internal const string Digest = "B91485A6FD78BE61EE1A24092A501037626FB7482E0C0BA0755BFFA00E2DC9C5";

        internal static MeasuredLevel[] Load()
        {
            var source = Resources.Load<TextAsset>("OisSixRoomHouse");
            if (!source) throw new InvalidDataException("The six-room demo is unavailable.");
            return Read(source.bytes);
        }

        // The phase 3 artifact is an authored benchmark. This adapter is deliberately not a PDF/image importer.
        internal static MeasuredLevel[] Read(byte[] bytes)
        {
            using var sha = SHA256.Create();
            Require(BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "") == Digest, "Six-room demo digest mismatch.");
            var rows = JObject.Parse(System.Text.Encoding.UTF8.GetString(bytes))["project"]["floors"];
            var levels = rows.Select(floor => new MeasuredLevel((string)floor["id"], (string)floor["name"],
                (double)floor["elevation"], Point(floor["alignment"]), ReadPlan(floor), "fixture:" + (string)floor["id"])).ToArray();
            string error = MeasuredLevel.ValidateHouse(levels);
            Require(error == null, error);
            return levels;
        }

        static PlanPoint Point(JToken token) => new((double)token["x"], (double)token["z"]);

        static FloorPlan ReadPlan(JToken floor)
        {
            var rooms = floor["rooms"].Select(row =>
            {
                string id = (string)row["id"];
                var vertices = row["polygon"].Select(Point).ToArray();
                double ceiling = (double?)row["ceiling"] ?? (double)floor["ceiling"];
                Require(PlanRoom.TryDraw(id, (string)row["name"], vertices, ceiling, out var room, out var error), error);
                var items = floor["items"].Where(item => (string)item["roomId"] == id).Select(item =>
                {
                    string revision = $"{(string)item["assetId"]}@{(string)item["assetVersion"]}#{(string)item["assetHash"]}";
                    Require(FurnitureAsset.Find(revision) != null, $"The demo model {revision} is unavailable.");
                    double yaw = (((double)item["yaw"] * 180 / Math.PI) % 360 + 360) % 360;
                    return new FurnitureItem((string)item["id"], revision, Point(item) - room.Center, yaw, (bool)item["locked"]);
                }).ToArray();
                return new PlanRoom(room.Id, room.Name, room.Shape, room.Center, room.Interior, room.Profile, items);
            }).ToArray();
            var plan = new FloorPlan(rooms);
            foreach (var row in floor["openings"])
            {
                Require((string)row["type"] == "open", "Unexpected opening type in the pinned demo.");
                var source = floor["walls"].Single(wall => (string)wall["id"] == (string)row["wallId"]);
                var a = Point(source["a"]);
                var axis = Point(source["b"]) - a;
                axis *= 1 / axis.Length;
                double width = (double)row["width"];
                var start = a + axis * (double)row["offset"];
                var end = start + axis * width;
                var wall = plan.Walls().Single(w => PlanGeometry.DistanceToSegment((start + end) * .5, w.A, w.B) < .001);
                var face = wall.Faces[0];
                double openingStart = PlanGeometry.Along(face.Forward == (PlanPoint.Dot(axis, wall.Axis) > 0) ? start : end, wall.A, wall.Axis);
                double corner = PlanGeometry.Along(face.Room.Inside()[face.Edge], wall.A, wall.Axis);
                plan = plan.WithOpening(PlanOpening.OnWall((string)row["id"], wall, face, OpeningKind.Doorway,
                    Math.Abs(corner - openingStart), width, (double)row["height"]));
            }
            return plan;
        }

        static void Require(bool condition, string error)
        {
            if (!condition) throw new InvalidDataException(error);
        }
    }
}
