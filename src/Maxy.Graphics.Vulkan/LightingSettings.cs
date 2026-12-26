namespace Maxy.Rendering;

/// <summary>One environment shared by all views. Angles in degrees, azimuth from +Z towards +X.</summary>
public sealed record LightingSettings
{
    public bool RealtimeGI { get; init; }
    public bool Sky { get; init; } = true;
    public bool Shadows { get; init; } = true;
    public int SkyPreset { get; init; }
    public float SunElevation { get; init; } = 54;
    public float SunAzimuth { get; init; } = 238;
    public float SunIntensity { get; init; } = 1;
    public float Ambient { get; init; } = 1;
    public float Bounce { get; init; } = 1;
    public float Fog { get; init; } = 1;
    public float Exposure { get; init; } = 1;

    public void Validate()
    {
        if (SkyPreset is < 0 or > 2 || SunElevation is not (>= 5 and <= 89) ||
            SunAzimuth is not (>= 0 and <= 360) || SunIntensity is not (>= 0 and <= 4) ||
            Ambient is not (>= 0 and <= 2) || Bounce is not (>= 0 and <= 3) ||
            Fog is not (>= 0 and <= 3) || Exposure is not (>= .1f and <= 3))
            throw new InvalidDataException("环境光照参数超出有效范围。");
    }
}
