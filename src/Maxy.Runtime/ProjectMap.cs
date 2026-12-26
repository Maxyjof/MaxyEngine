using System.Security.Cryptography;
using Maxy.Networking;

namespace Maxy.Runtime;

/// <summary>Resolve a logical map id under a trusted project. The digest identifies file versions only.</summary>
public sealed record ProjectMap(string Name, Document Scene, Guid Digest)
{
    public static ProjectMap Load(GameProject project, string name)
    {
        if (!MapOffer.ValidName(name)) throw new ArgumentException("地图名只允许 1–48 个字母、汉字、数字、短横线和下划线。");
        string path = Path.Combine(project.Root, name + ".scene");
        if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
            throw new InvalidDataException("地图不能指向链接文件。");
        using var file = File.OpenRead(path);
        var digest = new Guid(SHA256.HashData(file).AsSpan(0, 16));
        var scene = Document.Load(path, project.Module);
        project.Module.Validate(scene);
        return new(name, scene, digest);
    }
}
