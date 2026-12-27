namespace Maxy.Rendering;

/// <summary>One environment shared by all views. Angles in degrees, azimuth from +Z towards +X.</summary>
public sealed record LightingSettings(
    bool RealtimeGI = false, bool Sky = true, bool Shadows = true, int SkyPreset = 0,
    float SunElevation = 54, float SunAzimuth = 238, float SunIntensity = 1,
    float Ambient = 1, float Bounce = 1, float Fog = 1, float Exposure = 1,
    bool ScreenGI = true, bool Denoise = true, float ScreenStrength = 1,
    bool Reflections = false, bool HardwareRayTracing = false,
    bool VirtualGeometry = false, float GeometryError = 2, int GeometryPages = 256, bool RayTracedShadows = false)
{

    public void Validate()
    {
        if (SkyPreset is < 0 or > 2 || SunElevation is not (>= 5 and <= 89) ||
            SunAzimuth is not (>= 0 and <= 360) || SunIntensity is not (>= 0 and <= 4) ||
            Ambient is not (>= 0 and <= 2) || Bounce is not (>= 0 and <= 3) ||
            Fog is not (>= 0 and <= 3) || Exposure is not (>= .1f and <= 3) ||
            ScreenStrength is not (>= 0 and <= 3) || GeometryError is not (>= 0 and <= 32) ||
            GeometryPages is < 1 or > 8192)
            throw new InvalidDataException("环境光照参数超出有效范围。");
    }
}
