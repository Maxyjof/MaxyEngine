using System.Numerics;
using Maxy.Rendering;
using Maxy.Runtime;
using static System.MathF;

namespace PhysicsPlayground;

// Reuse the fixed quay geometry across frames. Only the truck and individual
// cargo transforms are regenerated for the simulation pass.
sealed class Yard
{
    private readonly List<Vertex> vertices = new(65000);
    private readonly int baseLength;
    private Matrix4x4 transform = Matrix4x4.Identity;
    private const int Navy = 0x273851;
    private const int Yellow = 0xFFC853;
    private const int White = 0xEEEDE3;
    private const int Teal = 0x154FFE0;

    internal static int Tint(string kind, int row) => kind switch
    {
        "Amber" => row % 2 == 0 ? 0xFF7332 : 0xFFBC37,
        "Cyan" => row % 2 == 0 ? 0x0CA4CE : 0x19D2C2,
        _ => row % 2 == 0 ? 0x7D65DD : 0xDE5797
    };

    private void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, int tint)
    {
        Vector3 color = new Vector3(tint >> 16, tint >> 8 & 255, tint & 255) / 255;
        Vertex va = new(Vector3.Transform(a, transform), color);
        Vertex vb = new(Vector3.Transform(b, transform), color);
        Vertex vc = new(Vector3.Transform(c, transform), color);
        Vertex vd = new(Vector3.Transform(d, transform), color);
        vertices.Add(va); vertices.Add(vb); vertices.Add(vc);
        vertices.Add(va); vertices.Add(vc); vertices.Add(vd);
    }

    private void Box(float x, float y, float z, float sx, float sy, float sz, int color)
    {
        Vector3 a = new(x - sx / 2, y - sy / 2, z - sz / 2);
        Vector3 b = a + Vector3.UnitX * sx, c = b + Vector3.UnitZ * sz, d = a + Vector3.UnitZ * sz;
        Vector3 v = Vector3.UnitY * sy;
        Quad(a, b, c, d, color); Quad(a + v, d + v, c + v, b + v, color);
        Quad(a, a + v, b + v, b, color); Quad(b, b + v, c + v, c, color);
        Quad(c, c + v, d + v, d, color); Quad(d, d + v, a + v, a, color);
    }

    private void Ring(float x, float y, float z, float radius, float width, int color, int segments = 56)
    {
        Vector3 center = new(x, y, z);
        for (int i = 0; i < segments; i++)
        {
            float a = i * Tau / segments, b = (i + 1) * Tau / segments;
            Vector3 p = new(Cos(a), 0, Sin(a)), q = new(Cos(b), 0, Sin(b));
            Quad(center + p * radius, center + q * radius, center + q * (radius - width),
                center + p * (radius - width), color);
        }
    }

    private void Crane(float x, float z, float angle)
    {
        transform = Matrix4x4.CreateRotationY(angle) * Matrix4x4.CreateTranslation(x, -1.9f, z);
        Box(0, -.35f, 0, 3, .7f, 2.3f, Navy);
        Box(0, .12f, 0, 1.8f, .24f, 1.8f, White);
        for (int i = -1; i <= 1; i += 2)
        {
            Box(i * .43f, 2, 0, .18f, 4, .3f, Yellow);
            Box(1, 4, i * .32f, 6.5f, .24f, .22f, Yellow);
            Box(i * .6f, 2.2f, -.58f, .12f, 4.4f, .14f, 0xF77C38);
        }
        for (int i = 1; i < 9; i++)
        {
            Box(0, i * .44f, 0, .86f, .1f, .2f, Yellow);
            Box(i * .65f - 1.85f, 4, 0, .12f, .22f, .72f, Navy);
        }
        Box(0, 3.2f, .54f, 1.15f, .98f, .94f, Yellow);
        Box(0, 3.34f, .68f, 1.19f, .46f, .83f, 0x346882);
        Box(-1.48f, 3.8f, 0, 1.38f, .86f, 1.16f, Navy);
        Box(3.7f, 3.1f, 0, .06f, 1.8f, .06f, Navy);
        Box(3.7f, 2.2f, 0, .42f, .3f, .3f, 0xFF5F31);
        transform = Matrix4x4.Identity;
    }

    private void Port()
    {
        var rnd = new Random(3007);
        Box(0, -3.8f, 0, 96, .6f, 96, 0x3A9ABC);
        for (int i = 0; i < 520; i++)
        {
            float x = rnd.NextSingle() * 43 - 21.5f;
            float z = rnd.NextSingle() * 32 - 19;
            float len = rnd.NextSingle() * 1.7f + .3f;
            float depth = rnd.NextSingle() * .14f;
            Quad(new(x, -3.46f, z), new(x + len, -3.46f, z),
                new(x + len, -3.46f, z + depth), new(x, -3.46f, z + depth),
                i % 4 == 0 ? 0x9BDDD9 : 0x60B8C1);
        }
        for (int i = -10; i <= 10; i++)
        {
            float h = rnd.NextSingle() * 5 + 2;
            float z = -15 - rnd.NextSingle() * 3;
            Box(i * 2.3f, -3.5f + h / 2, z, 2.24f, h, 4, 0x4C698A);
            Box(i * 2.3f, -3.55f + h, z, 2.28f, .11f, 4.2f, 0x9CB0C7);
            for (int j = 0; j < 4; j++)
                Box(i * 2.3f, h - 4.1f - j * .6f, z + 2, 1.85f, .24f, .08f, j % 2 == 0 ? 0x94D3DD : 0x345777);
        }
        Crane(-10, -8.1f, -.12f);
        Crane(11, -5, 2.55f);
        for (int i = 0; i < 2; i++)
        {
            transform = Matrix4x4.CreateRotationY(i == 0 ? .3f : -.5f) *
                        Matrix4x4.CreateTranslation(i == 0 ? -10 : 11, -3.2f, i == 0 ? 2 : 4);
            Box(0, 0, 0, 2.5f, .9f, 7, Navy);
            Box(0, .51f, 0, 2.55f, .14f, 7.1f, White);
            for (int k = 0; k < 3; k++)
                Box(0, 1, k * 1.23f + .2f, 2.2f, 1, 1.15f, k == 1 ? 0x44BBB7 : 0xFC7035);
            Box(0, 1.37f, -2.05f, 1.78f, 1.66f, 1.51f, White);
            Box(0, 1.8f, -2.05f, 1.86f, .37f, 1.59f, 0x225273);
            Box(0, 2.62f, -2.05f, .38f, .84f, .36f, 0xE65029);
        }
        transform = Matrix4x4.Identity;
    }

    internal Yard(bool preview)
    {
        if (preview) return;
        Port();
        Box(0, -1.08f, 0, 14.6f, 1.8f, 10.6f, Navy);
        Box(0, -1.5f, 0, 14.7f, .12f, 10.7f, 0xF6A440);
        Box(0, -.33f, 0, 14.7f, .12f, 10.7f, Teal);
        Box(0, -.14f, 0, 14.65f, .21f, 10.65f, 0x17253B);
        for (int x = -7; x < 7; x++)
            for (int z = -5; z < 5; z++)
                Box(x + .5f, -.034f, z + .5f, .976f, .068f, .976f,
                    (x + z) % 2 == 0 ? 0x546D86 : 0x526880);

        Ring(0, .008f, 0, 2.45f, .064f, White);
        Ring(0, .009f, 0, 2.31f, .025f, 0x9AAFC1);
        Ring(0, .012f, 0, .63f, .08f, 0xA3BBCC);
        Ring(0, .008f, 3.35f, 1.16f, .064f, Yellow);
        for (int i = 0; i < 2; i++)
        {
            var z = 1.15f + i * .43f;
            foreach (int s in new[] { -1, 1 })
                Quad(new(0, .014f, z), new(.42f * s, .014f, z + .27f),
                     new(.42f * s, .014f, z + .46f), new(0, .014f, z + .19f), Yellow);
        }
        foreach (int s in new[] { -1, 1 })
        {
            Box(0, .06f, 5.16f * s, 14.65f, .22f, .3f, Navy);
            Box(7.16f * s, .06f, 0, .3f, .22f, 10.65f, Navy);
            Box(0, .012f, 4.8f * s, 13.6f, .013f, .05f, White);
            Box(6.8f * s, .012f, 0, .05f, .013f, 9.6f, White);
            for (int j = -6; j <= 6; j++)
            {
                Box(j, .18f, 5.16f * s, .84f, .035f, .12f, j % 3 == 0 ? Teal : White);
                Box(j, -.98f, 5.33f * s, .16f, 1.94f, .14f, 0x3E4D6C);
            }
            for (int j = -4; j <= 4; j++)
            {
                Box(7.16f * s, .18f, j, .16f, .035f, .87f, j % 3 == 0 ? Teal : Yellow);
                Box(7.3f * s, -.98f, j, .16f, 1.94f, .14f, 0x3E4D6C);
            }
            foreach (int t in new[] { -1, 1 })
            {
                float x = 6.98f * s, z = 4.98f * t;
                Box(x, -1.6f, z, .97f, 4.2f, .97f, 0x283A5C);
                Box(x, .46f, z, .99f, .19f, .99f, Yellow);
                Box(x, .63f, z, .58f, .15f, .58f, Navy);
                Box(x, .74f, z, .49f, .12f, .49f, Teal);
                for (int j = 0; j < 5; j++)
                {
                    float h = 4 + j * .45f;
                    Quad(new(h * s, .022f, 4.37f * t), new((h + .23f) * s, .022f, 4.37f * t),
                        new((h + .52f) * s, .022f, 4.65f * t), new((h + .29f) * s, .022f, 4.65f * t), Yellow);
                }
            }
        }
        baseLength = vertices.Count;
    }

    private void Truck(Matrix4x4 matrix, float time)
    {
        transform = matrix;
        Box(0, -.13f, 0, 1.11f, .43f, 1.16f, Navy);
        Box(0, .14f, 0, 1.02f, .46f, 1.06f, Yellow);
        Box(0, .36f, .09f, .78f, .44f, .73f, White);
        Box(0, .38f, .09f, .83f, .22f, .77f, 0x2C4465);
        Box(0, .64f, .12f, .28f, .1f, .24f, Sin(time * 12) > 0 ? 0x188B433 : 0xFF772D);
        Box(0, -.09f, -.55f, 1.31f, .59f, .21f, 0xFF7737);
        foreach (int s in new[] { -1, 1 })
        {
            Box(.53f * s, -.14f, 0, .22f, .65f, 1.1f, 0x16253C);
            Box(.53f * s, .15f, 0, .25f, .12f, .95f, 0xEFA932);
            Box(.28f * s, .11f, .54f, .21f, .1f, .069f, 0x1FFDE7B);
            Box(.17f * s, .36f, .49f, .082f, .15f, .04f, Teal);
            for (int i = -2; i <= 2; i++) Box(.642f * s, -.16f, i * .215f, .03f, .38f, .068f, 0x617696);
        }
    }

    private void Parcel(Matrix4x4 matrix, int tint, bool hit)
    {
        transform = matrix;
        Box(0, 0, 0, .96f, .96f, .96f, tint);
        Box(0, .03f, 0, 1, .123f, 1, hit ? Teal : Navy);
        Box(0, 0, 0, .135f, 1, .99f, hit ? Teal : White);
        Box(0, 0, 0, .99f, .99f, .135f, hit ? Teal : White);
        Box(.273f, .24f, .49f, .22f, .15f, .02f, White);
        Box(.257f, .24f, .503f, .112f, .045f, .01f, Navy);
    }

    private void AuthoredObject(Document scene, Node node, float time)
    {
        Matrix4x4 local = scene.Matrix(node);
        if (node.Kind == "Driver")
            Truck(Matrix4x4.CreateTranslation(0, .51f, 0) * local, time);
        else
            for (int i = 0; i < GameModule.Count(node.Kind); i++)
                Parcel(Matrix4x4.CreateScale(GameModule.Side) *
                    Matrix4x4.CreateTranslation(0, (i + .5f) * GameModule.Side, 0) * local, Tint(node.Kind, i), false);
    }

    private void SimulatedParcel(Session.Cargo box)
        => Parcel(Matrix4x4.CreateScale(box.Size) * box.Entity.Transform.WorldMatrix, box.Tint, box.HitFrame >= 0);

    // Drop the dock and transient hit particles. A tipped stack remains one
    // selectable scene object, even after its bodies have separated.
    internal Vertex[] ObjectMesh(Document scene, Session? play, float time, Node node)
    {
        vertices.Clear();
        if (play == null) AuthoredObject(scene, node, time);
        else if (node.Kind == "Driver") Truck(play.Vehicle.Transform.WorldMatrix, time);
        else foreach (var box in play.Crates)
            if (box.Stack == node.Id) SimulatedParcel(box);
        return vertices.ToArray();
    }

    internal List<Vertex> Build(Document scene, Session? play, float time)
    {
        vertices.RemoveRange(baseLength, vertices.Count - baseLength);
        if (play is null)
        {
            foreach (var node in scene.Items) AuthoredObject(scene, node, time);
        }
        else
        {
            Truck(play.Vehicle.Transform.WorldMatrix, time);
            foreach (var box in play.Crates)
            {
                SimulatedParcel(box);
                int elapsed = play.Frame - box.HitFrame;
                if (box.HitFrame < 0 || elapsed >= 25) continue;
                transform = Matrix4x4.CreateTranslation(box.Entity.Transform.Position);
                for (int i = 0; i < 6; i++)
                {
                    float a = i * Tau / 6 + elapsed * .04f, r = .48f + elapsed * .042f;
                    float p = .115f - elapsed * .0035f;
                    Box(Cos(a) * r, .38f + elapsed * .048f, Sin(a) * r, p, p, p, i % 2 == 0 ? Teal : Yellow);
                }
            }
        }
        return vertices;
    }
}
