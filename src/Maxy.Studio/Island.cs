using System.Numerics;
using Maxy.Rendering;
using CubeRun;
using static System.MathF;

namespace Maxy.Studio;

sealed class Island
{
    readonly List<Vertex> mesh = new(90000);
    readonly int terrainCount;
    Matrix4x4 local = Matrix4x4.Identity;
    static Vector3 Color(int c) => new Vector3(c >> 16, (c >> 8) & 255, c & 255) / 255;
    void Tri(Vector3 a, Vector3 b, Vector3 c, int tint)
    {
        var color = Color(tint);
        mesh.Add(new(Vector3.Transform(a, local), color));
        mesh.Add(new(Vector3.Transform(b, local), color));
        mesh.Add(new(Vector3.Transform(c, local), color));
    }
    void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, int tint)
    {
        Tri(a, b, c, tint); Tri(a, c, d, tint);
    }
    void Box(float x, float y, float z, float w, float h, float d, int tint)
    {
        w /= 2; d /= 2;
        Vector3 a = new(x - w, y, z - d), b = new(x + w, y, z - d), c = new(x + w, y, z + d), e = new(x - w, y, z + d), u = new(0, h, 0);
        Quad(a, b, c, e, tint); Quad(a + u, b + u, c + u, e + u, tint);
        Quad(a, b, b + u, a + u, tint); Quad(b, c, c + u, b + u, tint);
        Quad(c, e, e + u, c + u, tint); Quad(e, a, a + u, e + u, tint);
    }
    void Cone(float x, float y, float z, float bottom, float top, float h, int n, int tint, float phase = 0)
    {
        for (int i = 0; i < n; i++)
        {
            float a = phase + i * Tau / n, b = phase + (i + 1) * Tau / n;
            Vector3 p = new(x, y, z), q = p + Vector3.UnitY * h, r = new(Cos(a), 0, Sin(a)), s = new(Cos(b), 0, Sin(b));
            Quad(p + bottom * r, p + bottom * s, q + top * s, q + top * r, tint);
            Tri(q, q + top * r, q + top * s, tint);
        }
    }
    void Tree(float x, float y, float z, float s)
    {
        Cone(x, y, z, .135f * s, .1f * s, 1.3f * s, 6, 0x76513B);
        Cone(x, y + .43f * s, z, .82f * s, .12f * s, 1.27f * s, 8, 0x176957);
        Cone(x, y + 1.02f * s, z, .69f * s, .09f * s, 1.14f * s, 7, 0x248461, .6f);
        Cone(x, y + 1.55f * s, z, .51f * s, 0, 1.16f * s, 7, 0x47A563);
    }
    public Island(bool empty = false)
    {
        if (empty) return;
        var rng = new Random(87);
        float R() => rng.NextSingle();
        for (int i = 0; i < 36; i++)
        {
            float a = i * Tau / 36, rad = 17 + R() * 25;
            float x = Sin(a) * rad, z = Cos(a) * rad, y = R() * 6 - 6;
            Cone(x, -15, z, 6, 2, 15 + y, 7, 0x7292AD);
            Cone(x, y, z, 2.1f, 1.8f, .42f, 7, 0x78AEA0);
            Tree(x, y + .4f, z, 1.4f);
            Tree(x + 1, y + .4f, z - .6f, .87f);
        }
        for (int x = -7; x < 7; x++) for (int z = -5; z < 5; z++)
        {
            float h = 2 + R() * 2;
            if (x is -7 or 6 || z is -5 or 4)
            {
                Box(x + .5f, -h, z + .5f, 1, h - .36f, 1, R() > .4 ? 0x596377 : 0x677287);
                Box(x + .5f, -.6f, z + .5f, 1, .32f, 1, 0x987056);
            }
            Box(x + .5f, -.31f, z + .5f, 1, .31f, 1, R() > .5 ? 0x8AC15F : 0x90C460);
        }
        Box(0, -2.8f, 0, 12, 2.4f, 8, 0x445470);
        for (int j = 0; j < 175; j++)
        {
            float x = R() * 13.8f - 6.9f, z = R() * 9.8f - 4.9f;
            if (Abs(x) < 5.9 && Abs(z) < 4 && R() < .7) continue;
            for (int i = -1; i <= 1; i++) Cone(x + i * .09f, 0, z + R() * .12f, .065f, 0, .1f + R() * .19f, 4, R() < .5 ? 0x5E9F48 : 0xBCDE62);
            if (j % 3 == 0) Box(x, .12f, z, .13f, .13f, .13f, j % 2 == 0 ? 0xFFF9BD : 0xFF9353);
        }
        for (int i = 0; i < 21; i++)
        {
            float x = -5 + i * .5f, z = 2.8f - .42f * Sin(i * .57f) + .23f * R();
            Cone(x, .002f, z, .23f + R() * .16f, .24f + R() * .09f, .036f, 6, i % 2 == 0 ? 0xD4C599 : 0xBDBE98, i);
        }
        for (int i = 0; i < 19; i++)
            Cone(-4.85f + .25f * Cos(i), .002f, 3 - i * .32f, .24f, .2f, .032f, 5, 0xD4C599, i);
        for (int i = 0; i < 14; i++)
        {
            float x = i - 6.5f, z = i % 2 == 0 ? -5.25f : 5.27f;
            Cone(x, -1, z, .65f, .4f, 1.2f, 6, 0x717F8D);
            Cone(x, .18f, z, .44f, .24f, .25f, 6, 0x77AC4B);
        }
        terrainCount = mesh.Count;
    }

    public List<Vertex> Build(Scene scene, Run? run, float time)
    {
        mesh.RemoveRange(terrainCount, mesh.Count - terrainCount);
        foreach (var item in scene.Items)
        {
            if (run?.Collected.Contains(item) == true) continue;
            var pos = item.Kind == "Player" ? run?.Position ?? item.Position : item.Position;
            var script = run?.Scripts.GetValueOrDefault(item);
            local = Matrix4x4.CreateScale(item.Scale) * Matrix4x4.CreateRotationY(item.Yaw * PI / 180 + (script?.Angle ?? 0)) *
              Matrix4x4.CreateTranslation(pos.X, item.Y + (script?.Lift ?? 0), pos.Y);
            switch (item.Kind)
            {
                case "Pine": Tree(0, 0, 0, 1); break;
                case "Rock": Cone(0, 0, 0, .69f, .38f, .58f, 7, 0x82919C, .4f); Cone(.45f, 0, .2f, .32f, .16f, .27f, 6, 0x9EABAA); break;
                case "Cube": Box(0, 0, 0, 1, 1, 1, 0xDD815A); break;
                case "Wall":
                    Box(0, 0, 0, 1.14f, .22f, 1.14f, 0x646C79);
                    Box(0, .22f, 0, 1, .17f, 1, 0xA5ACA8);
                    Box(0, .39f, 0, .9f, 1.04f, .9f, 0x788897);
                    Box(0, 1.22f, 0, .96f, .09f, .96f, 0xEABB66);
                    Box(0, 1.41f, 0, 1.125f, .23f, 1.125f, 0xB8BDB5);
                    Box(0, 1.64f, 0, 1.14f, .1f, 1.14f, 0x6B9E51);
                    Box(0, .72f, .46f, .15f, .31f, .04f, 0xFFE188);
                    Cone(-.28f, 1.72f, .23f, .16f, 0, .33f, 5, 0xB4D957);
                    break;
                case "Player":
                    Box(0, .08f, 0, .66f, .66f, .65f, 0xFFF9EB);
                    Box(0, .22f, .33f, .54f, .34f, .08f, 0x233349);
                    Box(0, .14f, 0, .73f, .12f, .72f, 0xF04F2E);
                    foreach (int s in new[] { -1, 1 })
                    {
                        Box(.14f * s, .31f, .385f, .072f, .16f, .035f, 0x168F5FF);
                        Box(.19f * s, 0, 0, .21f, .135f, .39f, 0x25314A);
                        Box(.35f * s, .3f, 0, .105f, .26f, .26f, 0xF08E37);
                    }
                    Box(0, .74f, 0, .2f, .095f, .2f, 0xFF7F32);
                    break;
                case "Gem":
                    Cone(0, .018f, 0, .46f, .41f, .09f, 8, 0x5A796B);
                    Cone(0, .11f, 0, .4f, .37f, .06f, 8, 0xFFCE55);
                    var phase = time * .9f + pos.X;
                    Cone(0, .45f, 0, 0, .36f, .59f, 6, 0xFF8410, phase);
                    Cone(0, 1.04f, 0, .36f, .21f, .28f, 6, 0xFFD742, phase);
                    Cone(0, 1.32f, 0, .21f, 0, .12f, 6, 0x139F998, phase);
                    for (int j = 0; j < 5; j++)
                    {
                        float a = phase + j * 1.26f;
                        Box(Cos(a) * .47f, .3f + ((j * .41f + time * .45f) % 1.3f), Sin(a) * .47f, .063f, .063f, .063f, 0x146F070);
                    }
                    break;
                case "Goal":
                    int glow = run?.Collected.Count == scene.Total ? 0x140FFD3 : 0xA476FF;
                    Cone(0, 0, 0, 1, .9f, .2f, 12, 0x545277);
                    Cone(0, .2f, 0, .82f, .79f, .06f, 12, glow);
                    Cone(0, .26f, 0, .67f, .66f, .025f, 12, 0x3E3956);
                    var basis = local;
                    for (int i = 0; i < 16; i++)
                    {
                        var a = i * Tau / 16;
                        local = Matrix4x4.CreateRotationZ(a) * Matrix4x4.CreateTranslation(0, 1.12f, 0) * basis;
                        Box(0, .78f, 0, .35f, .2f, .28f, 0x554579);
                        Box(0, .73f, .09f, .32f, .105f, .16f, glow);
                        if (i % 4 == 0) Box(0, .86f, 0, .21f, .25f, .37f, 0xFCD479);
                    }
                    break;
            }
        }
        return mesh;
    }
}
