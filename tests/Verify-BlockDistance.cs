#!/usr/bin/env dotnet
#:include ../src/Maxy.Graphics.Vulkan/BlockDistance.cs
#:property PublishAot=false
using System.Diagnostics;
using System.Numerics;
using Maxy.Rendering;

// dotnet run -c Release --file tests/Verify-BlockDistance.cs
var voxels = new uint[128 * 64 * 128];
var field = new int[32 * 16 * 32];
var rng = new Random(306);
int comparisons = 0, skipped = 0, hits = 0;
static int Cell(int x, int y, int z) => x + 128 * (y + 64 * z);
static int Block(int x, int y, int z) => x + 32 * (y + 16 * z);

void Verify(string name)
{
    Array.Fill(field, int.MinValue);
    BlockDistance.Build(voxels, field);
    var occupied = new bool[field.Length];
    for (int z = 0; z < 128; ++z)
    for (int y = 0; y < 64; ++y)
    for (int x = 0; x < 128; ++x)
        if (voxels[Cell(x,y,z)] != 0)
            occupied[Block(x/4,y/4,z/4)] = true;

    var solid = new List<(int x,int y,int z)>();
    var empty = new List<(int x,int y,int z)>();
    for (int z = 0; z < 32; ++z)
    for (int y = 0; y < 16; ++y)
    for (int x = 0; x < 32; ++x)
        (occupied[Block(x,y,z)] ? solid : empty).Add((x,y,z));

    // Independent nearest-opposite search. Exterior air enters at the nearest face.
    for (int z = 0; z < 32; ++z)
    for (int y = 0; y < 16; ++y)
    for (int x = 0; x < 32; ++x)
    {
        int id = Block(x,y,z);
        bool inside = occupied[id];
        int d = inside ? Math.Min(Math.Min(x+1,32-x), Math.Min(Math.Min(y+1,16-y), Math.Min(z+1,32-z))) : 64;
        foreach (var p in inside ? empty : solid)
        {
            if (d == 1) break;
            d = Math.Min(d, Math.Max(Math.Abs(x-p.x), Math.Max(Math.Abs(y-p.y), Math.Abs(z-p.z))));
        }
        int expected = inside ? -d : d;
        if (field[id] != expected) throw new Exception($"{name}: ({x},{y},{z}) {field[id]} vs {expected}");
    }
    // Compare the first hit for identical fixed-step sample positions.
    for (int i = 0; i < 20000; i++)
    {
        var p = new Vector3(rng.NextSingle()*128, rng.NextSingle()*64, rng.NextSingle()*128);
        if (i % 4 == 0) p = new Vector3((int)p.X/4, (int)p.Y/4, (int)p.Z/4) * 4;
        var dir = i % 7 == 0 ? Vector3.UnitX :
            Vector3.Normalize(new Vector3(rng.NextSingle(), rng.NextSingle(), rng.NextSingle()) - new Vector3(.5f));
        float step = i % 2 == 0 ? 1f : .92f;
        int reference = Hit(p,dir,step,false), accelerated = Hit(p,dir,step,true);
        if (reference != accelerated) throw new Exception($"{name}: first hit {reference} vs {accelerated}");
        comparisons++;
        if (reference >= 0) hits++;
    }
    Console.WriteLine($"{name}: all {field.Length} distances exact, range [{field.Min()}, {field.Max()}]");
}

int Hit(Vector3 origin, Vector3 direction, float step, bool accelerate)
{
    for (int j = 0; j < 128; j++)
    {
        var v = origin + direction * (j * step);
        if (v.X < 0 || v.Y < 0 || v.Z < 0 || v.X >= 128 || v.Y >= 64 || v.Z >= 128) break;
        int x = (int)v.X, y = (int)v.Y, z = (int)v.Z;
        if (accelerate)
        {
            int d = field[Block(x/4,y/4,z/4)];
            if (d > 0)
            {
                int advance = Math.Max(1, (d-1)*4);
                skipped += Math.Min(127-j, advance-1);
                j += advance-1;
                continue;
            }
        }
        if (voxels[Cell(x,y,z)] != 0) return j;
    }
    return -1;
}

Verify("empty");
voxels[^1] = 0x80000000;
Verify("corner");
Array.Fill(voxels, uint.MaxValue);
Verify("solid");
for (int x = 60; x < 64; x++)
for (int y = 32; y < 36; y++)
for (int z = 40; z < 44; z++) voxels[Cell(x,y,z)] = 0;
Verify("interior void");
Array.Clear(voxels);
for (int z = 0; z < 128; z++)
for (int y = 0; y < 64; y++) voxels[Cell(59,y,z)] = 1;
Verify("thin divider");
for (int i = 0; i < 2000; i++) voxels[rng.Next(voxels.Length)] = 2;
Verify("scattered");
if (skipped == 0 || hits == 0) throw new Exception("No meaningful ray comparison");
int iterations = 200;
for (int i = 0; i < 32; ++i) BlockDistance.Build(voxels,field);
long allocated = GC.GetAllocatedBytesForCurrentThread();
long start = Stopwatch.GetTimestamp();
for (int i = 0; i < iterations; ++i) BlockDistance.Build(voxels,field);
var elapsed = Stopwatch.GetElapsedTime(start);
if (GC.GetAllocatedBytesForCurrentThread() != allocated) throw new Exception("Managed allocation");
Console.WriteLine($"PASS {comparisons} rays, {hits} hits, {skipped} skipped positions, {elapsed.TotalMilliseconds/iterations:F3} ms/build, 0 B allocated");
