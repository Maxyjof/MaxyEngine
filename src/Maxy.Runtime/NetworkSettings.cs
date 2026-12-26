using System.Text.Json.Serialization;

namespace Maxy.Runtime;

public partial record Node
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public NetworkSettings? Network { get; init; }
}

/// <summary>Scene-authored replication policy. Zero owner means server, zero range means global.</summary>
public sealed record NetworkSettings(
    bool SyncTransform = true,
    bool SyncRigidbody = false,
    bool SyncAnimator = false,
    int SyncRate = 20,
    float VisibilityRange = 0,
    int OwnerNumber = 0)
{
    internal void Validate(Node node)
    {
        if (SyncRate is < 1 or > 20 || OwnerNumber is < 0 or > 16 ||
            !float.IsFinite(VisibilityRange) || VisibilityRange is < 0 or > 10000)
            throw new InvalidDataException($"{node.Name} 的网络同步频率、所有者或可见范围无效");
        if (!SyncTransform && !SyncAnimator)
            throw new InvalidDataException($"{node.Name} 至少需要同步变换或动画");
        if (SyncRigidbody && (!SyncTransform || SyncAnimator || node.Parent.HasValue))
            throw new InvalidDataException($"{node.Name} 的网络刚体仅支持同步变换且未启用动画的根对象");
    }
}
