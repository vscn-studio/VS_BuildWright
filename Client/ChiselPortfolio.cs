using System.Security.Cryptography;
using System.Text;
using System.Xml.Linq;
using Buildwright.Core;
using Vintagestory.API.Common;
using Vintagestory.API.Util;

namespace Buildwright.Client;

// ChiselTools reads each file in chiselportfolio as an XmlSerializer PantographData.
// The two binary fields use Vintage Story's serializer, including its list encoding.
internal sealed class ChiselPortfolio
{
    internal const string DirectoryName = "chiselportfolio";
    internal string ContentKey { get; }
    internal byte[] Voxels { get; }
    internal byte[] Materials { get; }
    private readonly string[] codes;

    private ChiselPortfolio(ChiselVoxelData carving, string[] codes)
    {
        this.codes = codes;
        Voxels = SerializerUtil.Serialize(carving.VoxelCuboids.ToList());
        Materials = SerializerUtil.Serialize(carving.BlockIds);
        // Codes are portable across worlds. Exclude the position and world-specific IDs.
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hash.AppendData(Voxels);
        hash.AppendData(Encoding.UTF8.GetBytes(string.Join("\0", codes)));
        ContentKey = Convert.ToHexString(hash.GetHashAndReset());
    }

    internal static ChiselPortfolio? Create(ChiselVoxelData carving, System.Func<int, string?> resolveCode)
    {
        if (carving.BlockIds.Length is 0 or > 256 || carving.VoxelCuboids.Length == 0) return null;
        foreach (uint box in carving.VoxelCuboids)
        {
            if ((box >> 24) >= carving.BlockIds.Length) return null;
            for (int axis = 0; axis < 12; axis += 4)
                if (((box >> axis) & 15) > ((box >> (axis + 12)) & 15)) return null;
        }
        var codes = new string[carving.BlockIds.Length];
        for (int i = 0; i < codes.Length; i++)
        {
            int id = carving.BlockIds[i];
            if (id <= 0 || resolveCode(id) is not { Length: > 0 } code) return null;
            codes[i] = code;
        }
        return new(carving, codes);
    }

    internal static ChiselPortfolio? Create(ChiselVoxelData carving, IWorldAccessor world) =>
        Create(carving, id => id < world.Blocks.Count && world.GetBlock(id) is { IsMissing: false } block
            ? block.Code?.ToString() : null);

    internal static bool ValidName(string name)
    {
        // ChiselTools treats .vox as a different file format. Keep names portable between platforms.
        if (string.IsNullOrWhiteSpace(name) || name != name.Trim() || name.EndsWith('.') ||
            name.EndsWith(".vox", StringComparison.OrdinalIgnoreCase) ||
            name.Any(c => char.IsControl(c) || "<>:\"/\\|?*".Contains(c)) ||
            Encoding.UTF8.GetByteCount(name) > 255) return false;
        var stem = name.Split('.')[0].TrimEnd().ToUpperInvariant();
        return stem is not ("CON" or "PRN" or "AUX" or "NUL" or "CONIN$" or "CONOUT$") &&
            !(stem.Length == 4 && stem[..3] is "COM" or "LPT" && "123456789¹²³".Contains(stem[3]));
    }

    internal bool TrySave(string directory, string name)
    {
        if (!ValidName(name)) throw new ArgumentException("Invalid portfolio name.", nameof(name));
        var xml = new XElement("PantographData",
            new XElement("name", name),
            new XElement("voxeldata", Convert.ToBase64String(Voxels)),
            new XElement("matdata", Convert.ToBase64String(Materials)),
            new XElement("blockcodes", codes.Select(code => new XElement("string", code))),
            new XElement("materialPasteOK", false));
        string path = Path.Combine(directory, name);
        if (Path.Exists(path)) return false;
        string temporary = Path.Combine(directory, Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            using (var stream = File.Open(temporary, FileMode.CreateNew, FileAccess.Write)) xml.Save(stream);
            File.Move(temporary, path);
            return true;
        }
        catch (IOException) when (Path.Exists(path)) { return false; }
        finally { File.Delete(temporary); }
    }
}
