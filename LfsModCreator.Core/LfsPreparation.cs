using System.Text.Json;
using System.Text.RegularExpressions;
using System.IO.Compression;

namespace LfsModCreator.Core;

public enum LfsLodRole { VisualLod1, ShadowDistanceLod2, PhysicsCollisionLod3 }
public enum LfsCompatibilityProfile { WipTest, CompleteMod }

/// <summary>Optional LFS preparation choices stored with a project. Missing values in older projects use defaults.</summary>
public sealed class LfsPreparationSettings
{
    public Dictionary<string, LfsLodRole> ObjectLodRoles { get; set; } = new(StringComparer.Ordinal);
    public string? SkinId { get; set; }
    public LfsCompatibilityProfile CompatibilityProfile { get; set; } = LfsCompatibilityProfile.CompleteMod;
    public string SourceForwardAxis { get; set; } = "NegativeZ";
    public string SourceUpAxis { get; set; } = "PositiveY";
    public float SourceUnitsToMetres { get; set; } = 1f;
    public bool OrientationConfirmed { get; set; }
    public LfsPreparationSettings Clone() => new() { ObjectLodRoles = new(ObjectLodRoles, StringComparer.Ordinal), SkinId = SkinId, CompatibilityProfile=CompatibilityProfile, SourceForwardAxis=SourceForwardAxis, SourceUpAxis=SourceUpAxis, SourceUnitsToMetres=SourceUnitsToMetres, OrientationConfirmed=OrientationConfirmed };
}

public sealed record LfsPreparationIssue(string Code, string Message, string? ObjectId = null, string Severity = "Warning");
public sealed record LfsPreparationFile(string Path, string Kind, long SizeBytes, string CompatibilityState = "Not verified");

public sealed class LfsPreparationManifest
{
    public string Application { get; init; } = "LFS Mod Creator";
    public string ApplicationVersion { get; init; } = "unknown";
    public DateTimeOffset PreparedAtUtc { get; init; } = DateTimeOffset.UtcNow;
    public string GeometryUnits { get; init; } = "metres";
    public string GeometryAxes { get; init; } = "X right, Y forward, Z up";
    public List<LfsPreparationFile> Files { get; init; } = [];
    public Dictionary<string, string[]> LodAssignments { get; init; } = new(StringComparer.Ordinal);
    public List<string> Objects { get; init; } = [];
    public List<string> Warnings { get; init; } = [];
    public List<string> Limitations { get; init; } = ["This is an intermediate preparation package, not an LFS vehicle or publication archive.", "OBJ import in the documented LFS Editor workflow does not import material or texture mappings."];
    public string ValidationState { get; init; } = "Not verified by the official LFS Editor";
    public string? SkinId { get; init; }
}

public static class LfsPreparationValidation
{
    private static readonly Regex SkinName = new("^[A-Z0-9]{6}_[A-Z0-9_-]+\\.jpg$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    public static IReadOnlyList<LfsPreparationIssue> AnalyzeGeometry(IEnumerable<SceneObject> objects)
    {
        var issues = new List<LfsPreparationIssue>();
        foreach (var obj in objects)
        {
            if (obj.TriangleIndices.Count % 3 != 0) issues.Add(new("NON_TRIANGULATED", "Index count is not divisible by three.", obj.Id, "Error"));
            for (var i = 0; i + 2 < obj.TriangleIndices.Count; i += 3)
            {
                var a = obj.TriangleIndices[i]; var b = obj.TriangleIndices[i + 1]; var c = obj.TriangleIndices[i + 2];
                if (a < 0 || b < 0 || c < 0 || a >= obj.Positions.Count || b >= obj.Positions.Count || c >= obj.Positions.Count)
                { issues.Add(new("INDEX_OUT_OF_RANGE", "Triangle references a missing vertex.", obj.Id, "Error")); continue; }
                var p = obj.Positions[a]; var q = obj.Positions[b]; var r = obj.Positions[c];
                if (a == b || b == c || c == a || p.Length < 3 || q.Length < 3 || r.Length < 3) { issues.Add(new("DEGENERATE_FACE", "Degenerate triangle detected.", obj.Id)); continue; }
                var cross=Cross(q[0]-p[0],q[1]-p[1],q[2]-p[2],r[0]-p[0],r[1]-p[1],r[2]-p[2]);var length=MathF.Sqrt(cross.X*cross.X+cross.Y*cross.Y+cross.Z*cross.Z);
                if(length<1e-8f){issues.Add(new("DEGENERATE_FACE", "Degenerate triangle detected.", obj.Id));continue;}
                if(obj.Normals.Count>Math.Max(a,Math.Max(b,c))&&new[]{a,b,c}.Any(index=>obj.Normals[index] is{Length:>=3} normal&&normal[0]*cross.X+normal[1]*cross.Y+normal[2]*cross.Z < -length*0.25f)){issues.Add(new("NORMAL_ORIENTATION", "A vertex normal points against its triangle winding.", obj.Id));break;}
            }
            if (obj.Normals.Count == 0 || obj.Normals.Any(n => n is not { Length: >= 3 })) issues.Add(new("MISSING_NORMALS", "Some vertices have no usable normal; OBJ can be exported, but inspect shading in the target editor.", obj.Id));
            if (obj.TextureCoordinates.Count == 0 || obj.TextureCoordinates.Any(uv => uv is not { Length: >= 2 })) issues.Add(new("MISSING_UV", "Some vertices have no primary UV coordinates.", obj.Id));
            if (obj.TextureCoordinates.Where(uv => uv is { Length: >= 2 }).Any(uv => !float.IsFinite(uv![0]) || !float.IsFinite(uv[1]))) issues.Add(new("INVALID_UV", "UV coordinates contain non-finite values.", obj.Id, "Error"));
        }
        return issues;
    }

    public static bool IsSkinFileNameValid(string fileName) => SkinName.IsMatch(Path.GetFileName(fileName));
    public static bool IsSupportedSkinSize(int width, int height) => width == height && width is 1024 or 2048;
    private static (float X,float Y,float Z) Cross(float ax,float ay,float az,float bx,float by,float bz) => (ay*bz-az*by,az*bx-ax*bz,ax*by-ay*bx);
}

public static class LfsPreparationPackage
{
    public static IReadOnlyList<string> CreateLayout(string root, IEnumerable<string> lodFolders, bool textures, bool skins, bool validation, bool references,bool materials=false)
    {
        var full = Path.GetFullPath(root); Directory.CreateDirectory(full);
        var paths = new List<string>();
        void Add(string relative) { var path = Path.Combine(full, relative); Directory.CreateDirectory(path); paths.Add(path); }
        foreach (var lod in lodFolders.Distinct(StringComparer.OrdinalIgnoreCase)) Add(Path.Combine("GEOMETRY", lod));
        if (materials) Add("MATERIALS"); if (textures) Add("TEXTURES"); if (skins) Add("SKINS"); if (validation) Add("VALIDATION"); if (references) Add("REFERENCES");
        return paths;
    }

    public static void WriteManifest(string root, LfsPreparationManifest manifest)
    {
        var full = Path.GetFullPath(root); Directory.CreateDirectory(full);
        var manifestPath = Path.Combine(full, "manifest.json");
        var temp = manifestPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try { File.WriteAllText(temp, JsonSerializer.Serialize(manifest, new JsonSerializerOptions { WriteIndented = true })); File.Move(temp, manifestPath, true); }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }

    public static void WriteImportGuide(string root)
    {
        var text = "# LFS Editor import notes\n\nThis folder contains intermediate preparation files, not a native vehicle or publication archive.\n\n1. If copying into the official editor's `data/obj` folder, preserve the relative `GEOMETRY`, `MATERIALS`, and `TEXTURES` folder structure.\n2. Load the required OBJ manually in the Modeler. The documented importer loads points and triangles; it does not import material or texture mappings.\n3. The OBJ/MTL and `TEXTURES` folder are a portable reference package; configure materials and mappings manually in the official editor.\n4. Configure LOD roles, vehicle data, and Skin ID in the official editor.\n5. Use the official editor and website workflow to create and submit the final vehicle archive.\n\nReview `manifest.json` and `VALIDATION` for preparation warnings.\n";
        File.WriteAllText(Path.Combine(Path.GetFullPath(root), "README_LFS_IMPORT.md"), text);
    }

    public static string CreateZip(string root,string archivePath)
    {
        var source=Path.GetFullPath(root);if(!Directory.Exists(source))throw new DirectoryNotFoundException("Preparation package folder was not found.");
        var destination=Path.GetFullPath(archivePath);if(string.IsNullOrWhiteSpace(Path.GetExtension(destination)))destination+=".zip";
        if(destination.StartsWith(source+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))throw new InvalidOperationException("Save the ZIP outside the package folder so it cannot include itself.");
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);var temp=destination+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{ZipFile.CreateFromDirectory(source,temp,CompressionLevel.Optimal,true);File.Move(temp,destination,true);return destination;}
        finally{if(File.Exists(temp))File.Delete(temp);}
    }
}
