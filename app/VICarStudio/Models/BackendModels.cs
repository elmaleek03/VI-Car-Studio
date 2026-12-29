namespace GTA6TechStudio.Models;

public sealed class MaterialReport
{
    public int Index { get; set; }
    public string Shader { get; set; } = "";
    public string? Class { get; set; }
    public List<TextureSlot> Textures { get; set; } = new();
}

public sealed class TextureSlot
{
    public string Slot { get; set; } = "";
    public string? Role { get; set; }
    public string Status { get; set; } = "";
    public string? File { get; set; }
    public ulong? Width { get; set; }
    public ulong? Height { get; set; }
    public string? Format { get; set; }
}
