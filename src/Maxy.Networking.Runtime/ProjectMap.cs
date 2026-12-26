using System.Security.Cryptography;
using Maxy.Networking;

namespace Maxy.Runtime;

/// <summary>Resolve a logical map id under a trusted project. The digest identifies file versions only.</summary>
public sealed record ProjectMap(string Name, Document Scene, Guid Digest)
{
    static FileStream Open(string root, string name, FileOptions options)
    {
        if (!MapOffer.ValidName(name)) throw new ArgumentException("地图名只允许 1–48 个字母、汉字、数字、短横线和下划线。");
        string path = Path.Combine(root, name + ".scene");
        if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
            throw new InvalidDataException("地图不能指向链接文件。");
        return new(path, FileMode.Open, FileAccess.Read, FileShare.Read, 65536, options);
    }

    public static ProjectMap Load(GameProject project, string name)
    {
        using var file = Open(project.Root, name, FileOptions.SequentialScan);
        var digest = new Guid(SHA256.HashData(file).AsSpan(0, 16));
        file.Position = 0;
        var scene = Document.Load(file, project.Module);
        project.Module.Validate(scene);
        return new(name, scene, digest);
    }

    // The worker never holds a game module, calls user code or accesses any live World.
    internal static async Task<ProjectMap> ReadAsync(string root, MapOffer offer, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        await using var file = Open(root, offer.Name, FileOptions.Asynchronous | FileOptions.SequentialScan);
        var hash = await SHA256.HashDataAsync(file, token).ConfigureAwait(false);
        var digest = new Guid(hash.AsSpan(0, 16));
        if (digest != offer.Digest) throw new InvalidDataException("两端的场景文件内容不同。");
        file.Position = 0;
        var scene = await Document.LoadAsync(file, token).ConfigureAwait(false);
        return new(offer.Name, scene, digest);
    }
}
