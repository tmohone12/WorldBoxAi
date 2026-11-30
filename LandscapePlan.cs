using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace BoxAI
{
    public sealed class LandscapeJob
    {
        public string Id, Prompt, Status;
        public bool Repaint, Running;
        public int Width, Height, Layer, Cursor, Changed, Events, Attempts;
        public List<LandscapeLayer> Layers;
    }

    public sealed class LandscapeLayer
    {
        public string Shape, Power, Biome, Label;
        public int Radius;
        public int[][] Points;
    }

    internal static class LandscapePlan
    {
        private static int Percent(JToken value)
        {
            if (value?.Type != JTokenType.Integer || !int.TryParse(value.ToString(), out int n) || n < 0 || n > 100)
                throw new ReplyError("Use integer coordinates from 0 to 100.");
            return n;
        }

        internal static List<LandscapeLayer> Read(JObject reply, bool repaint, HashSet<string> terrain,
            HashSet<string> biomes, HashSet<string> events)
        {
            var items = reply["layers"] as JArray;
            if (items == null || items.Count == 0 || items.Count > 32) throw new ReplyError("Return 1 to 32 layers.");
            var plan = new List<LandscapeLayer>();
            foreach (var token in items)
            {
                if (!(token is JObject obj)) throw new ReplyError("Each layer must be a JSON object.");
                var layer = new LandscapeLayer { Shape = (string)obj["shape"], Power = (string)obj["power"],
                    Biome = (string)obj["biome"], Label = (string)obj["label"] };
                if (string.IsNullOrWhiteSpace(layer.Label)) layer.Label = layer.Power;
                if ((layer.Label?.Length ?? 0) > 80 || layer.Label?.Any(char.IsControl) == true)
                    throw new ReplyError("Use a short layer name.");
                bool isEvent = layer.Shape == "event", fill = layer.Shape == "fill";
                if (fill != (repaint && plan.Count == 0)) throw new ReplyError(repaint ?
                    "Start the repaint with one fill layer." : "Use local shapes in Sculpt mode.");
                if (!(isEvent ? events : terrain).Contains(layer.Power)) throw new ReplyError("Choose a power from the supplied palette.");
                if (layer.Biome != null && (!biomes.Contains(layer.Biome) || (layer.Power != "tile_soil" && layer.Power != "tile_high_soil")))
                    throw new ReplyError("Apply an offered biome only on soil or high soil.");
                var points = obj["points"] as JArray;
                int count = points?.Count ?? 0;
                bool valid = fill ? count == 0 : isEvent ? count == 1 : layer.Shape == "ellipse" ? count == 2 :
                    layer.Shape == "path" ? count >= 2 && count <= 32 : layer.Shape == "polygon" && count >= 3 && count <= 32;
                if (!valid) throw new ReplyError("Use the documented shape and number of points.");
                layer.Points = (points ?? new JArray()).Select(p =>
                {
                    if (!(p is JArray pair) || pair.Count != 2) throw new ReplyError("Each point needs [x,y].");
                    return new[] { Percent(pair[0]), Percent(pair[1]) };
                }).ToArray();
                if (layer.Shape == "path")
                {
                    layer.Radius = Percent(obj["radius"]);
                    if (layer.Radius < 1 || layer.Radius > 25) throw new ReplyError("Use a path radius from 1 to 25.");
                }
                plan.Add(layer);
            }
            return plan;
        }
    }

    // Coordinates are percentages of the playable map. Path thickness is isotropic on rectangular worlds.
    internal sealed class LandscapeFootprint
    {
        private readonly Vector2[] points;
        private readonly float radius;
        private readonly string shape;
        private readonly int left, bottom, columns;
        internal readonly int Count;

        internal LandscapeFootprint(LandscapeLayer layer, int width, int height)
        {
            shape = layer.Shape;
            points = layer.Points.Select(p => new Vector2(Mathf.RoundToInt(p[0] * (width - 1) / 100f),
                Mathf.RoundToInt(p[1] * (height - 1) / 100f))).ToArray();
            radius = Mathf.Max(.5f, layer.Radius * Mathf.Min(width, height) / 100f);
            int pad = shape == "path" ? Mathf.CeilToInt(radius) : 0;
            left = shape == "fill" ? 0 : Math.Max(0, (int)points.Min(p => p.x) - pad);
            bottom = shape == "fill" ? 0 : Math.Max(0, (int)points.Min(p => p.y) - pad);
            int right = shape == "fill" ? width - 1 : Math.Min(width - 1, (int)points.Max(p => p.x) + pad);
            int top = shape == "fill" ? height - 1 : Math.Min(height - 1, (int)points.Max(p => p.y) + pad);
            columns = right - left + 1;
            Count = columns * (top - bottom + 1);
        }

        internal bool Cell(int index, out int x, out int y)
        {
            x = left + index % columns;
            y = bottom + index / columns;
            if (shape == "fill" || shape == "event") return true;
            var point = new Vector2(x, y);
            if (shape == "ellipse")
            {
                var middle = (points[0] + points[1]) * .5f;
                float dx = (x - middle.x) / Mathf.Max(.5f, Mathf.Abs(points[1].x - middle.x));
                float dy = (y - middle.y) / Mathf.Max(.5f, Mathf.Abs(points[1].y - middle.y));
                return dx * dx + dy * dy <= 1f;
            }
            bool inside = false;
            for (int i = shape == "path" ? 1 : 0; i < points.Length; i++)
            {
                var a = points[(i + points.Length - 1) % points.Length];
                var b = points[i];
                var edge = b - a;
                float t = edge.sqrMagnitude == 0 ? 0 : Mathf.Clamp01(Vector2.Dot(point - a, edge) / edge.sqrMagnitude);
                float distance = (point - (a + t * edge)).sqrMagnitude;
                if (distance <= (shape == "path" ? radius * radius : .00001f)) return true;
                if (shape == "polygon" && (a.y > y) != (b.y > y) && x < a.x + (y - a.y) * edge.x / edge.y) inside = !inside;
            }
            return inside;
        }
    }
}
