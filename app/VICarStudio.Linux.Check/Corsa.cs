using System.IO.Compression;
using System.Numerics;
using System.Text;
using System.Text.RegularExpressions;
using GTA6TechStudio.Scene;

/// <summary>Writes a car as a mod of Assetto Corsa has it (backend/src/kn5.rs tells the format), so that the import can be tried without one.</summary>
internal static class Corsa
{
    /// <param name="looks">what each material of the model is made of, as the converter guesses</param>
    public static void Pack(string glb, IReadOnlyDictionary<string, string> looks, string zip)
    {
        var scene = Scene3D.Load(glb);
        // the game's cars face -z, these +z
        var turn = Matrix4x4.CreateRotationY(MathF.PI);
        var glass = scene.Meshes.Where(m => Regex.IsMatch(m.Name, "^(window|windscreen)", RegexOptions.IgnoreCase)).Select(m => m.Material).ToHashSet();
        var b = new MemoryStream();
        var w = new BinaryWriter(b);
        void Text(string s) { var t = Encoding.UTF8.GetBytes(s); w.Write(t.Length); w.Write(t); }
        void Node(string name, int children, Vector3 at)
        {
            w.Write(1); Text(name); w.Write(children); w.Write(true);
            foreach (var v in new[] { 1f, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, at.X, at.Y, at.Z, 1 }) w.Write(v);
        }
        w.Write(Encoding.ASCII.GetBytes("sc6969")); w.Write(6); w.Write(0);
        w.Write(scene.Images.Count);
        foreach (var (i, picture) in scene.Images) { w.Write(1); Text($"tex_{i}.dds"); w.Write(picture.Length); w.Write(picture); }
        w.Write(scene.Materials.Count);
        foreach (var (m, i) in scene.Materials.Select((m, i) => (m, i)))
        {
            var look = glass.Contains(i) ? "glass" : looks.GetValueOrDefault(m.Name, "plastic");
            Text(look switch { "paint" => "EXT_Carpaint", "glass" => "EXT_Glass", "headlight" or "taillight" => "EXT_Lights", "wheel" => "RIM", _ => "EXT_" + look } + $"_{i}");
            Text(look == "paint" ? "ksPerPixelMultiMap_damage_dirt" : "ksPerPixelMultiMap");
            w.Write(look == "glass"); w.Write(false); w.Write(0);
            w.Write(1); Text("ksAmbient"); w.Write(new byte[40]);
            w.Write(m.Base < 0 ? 0 : 1);
            if (m.Base >= 0) { Text("txDiffuse"); w.Write(0); Text($"tex_{m.Base}.dds"); }
        }
        string Of(Mesh3D mesh)
        {
            var n = mesh.Name.ToLowerInvariant();
            if (Regex.IsMatch(n, @"^wheel \d")) { var at = Middle(new[] { mesh }, turn); return "WHEEL_" + (at.X > 0 ? "L" : "R") + (at.Z > 0 ? "F" : "R"); }
            if (Regex.IsMatch(n, @"^(door_dside_f|window_lf)")) return "DOOR_L";
            if (Regex.IsMatch(n, @"^(door_pside_f|window_rf)")) return "DOOR_R";
            return n.StartsWith("bonnet") ? "MOTORHOOD" : n.StartsWith("boot") ? "REAR_HOOD" : n.StartsWith("steering") ? "STEER_HR" : "BODY";
        }
        var parts = scene.Meshes.Where(m => m.Indices.Length > 0).GroupBy(Of).ToList();
        Node("car_root", parts.Count, default);
        foreach (var part in parts)
        {
            var at = part.Key.StartsWith("WHEEL") ? Middle(part, turn) : default;
            Node(part.Key, part.Count(), at);
            foreach (var m in part)
            {
                w.Write(2); Text(m.Name); w.Write(0); w.Write(true);
                w.Write(true); w.Write(true); w.Write(false);
                int n = m.Vertices.Length / Mesh3D.Stride;
                if (n > 65535) throw new InvalidDataException($"{m.Name} has {n} corners");
                w.Write(n);
                for (int i = 0; i < n; i++)
                {
                    var v = m.Vertices.AsSpan(i * Mesh3D.Stride, Mesh3D.Stride);
                    var p = Vector3.Transform(new Vector3(v), m.Place * turn) - at;
                    var d = Vector3.Normalize(Vector3.TransformNormal(new Vector3(v[3..]), m.Place * turn));
                    foreach (var f in new[] { p.X, p.Y, p.Z, d.X, d.Y, d.Z, v[10], v[11], 1, 0, 0 }) w.Write(f);
                }
                w.Write(m.Indices.Length);
                foreach (var i in m.Indices) w.Write((ushort)i);
                w.Write(m.Material); w.Write(0); w.Write(0f); w.Write(0f);
                for (int i = 0; i < 4; i++) w.Write(1f);
                w.Write(true);
            }
        }
        using var to = ZipFile.Open(zip, ZipArchiveMode.Create);
        void Put(string name, byte[] what) { using var s = to.CreateEntry(name).Open(); s.Write(what); }
        Put("content/cars/test_cheetah/test_cheetah.kn5", b.ToArray());
        Put("content/cars/test_cheetah/collider.kn5", Encoding.ASCII.GetBytes("sc6969"));
        Put("content/cars/test_cheetah/ui/ui_car.json", "{}"u8.ToArray());
    }

    private static Vector3 Middle(IEnumerable<Mesh3D> of, Matrix4x4 turn)
    {
        var (low, high) = (new Vector3(float.MaxValue), new Vector3(float.MinValue));
        foreach (var m in of)
            for (int i = 0; i < m.Vertices.Length; i += Mesh3D.Stride)
            {
                var p = Vector3.Transform(new Vector3(m.Vertices.AsSpan(i, 3)), m.Place * turn);
                (low, high) = (Vector3.Min(low, p), Vector3.Max(high, p));
            }
        return (low + high) / 2;
    }
}
