using System.Security.Cryptography;
using Maxy.Networking;
using Maxy.Runtime;

static class MapStreamingChecks
{
    public static void Run()
    {
        var temp = Directory.CreateTempSubdirectory("Maxy-MapLoader-");
        string path = Path.Combine(temp.FullName, "Garden.scene");
        try
        {
            var expected = new Document([new Node("花园", "Cube")]);
            expected.Save(path);
            var digest = new Guid(SHA256.HashData(File.ReadAllBytes(path)).AsSpan(0, 16));
            var offer = new MapOffer("Garden", 2, digest);
            using var loader = new MapLoader(temp.FullName);
            ProjectMap Await(MapOffer request)
            {
                ProjectMap? result = null;
                if (!SpinWait.SpinUntil(() => (result = loader.Poll(request)) != null, 5000))
                    throw new TimeoutException("Map task stalled.");
                return result!;
            }
            loader.Prefetch(offer);
            if (!SpinWait.SpinUntil(() => loader.IsPrepared, 5000)) throw new TimeoutException();
            if (Await(offer).Scene.Items.Single().Id != expected.Items.Single().Id ||
                loader.Loads != 1 || loader.PrefetchHits != 1)
                throw new Exception("Prepared scene not reused.");
            Console.WriteLine("PASS prepared immutable input and exact revision reuse");

            loader.Prefetch(offer with { Digest = Guid.NewGuid() });
            if (Await(offer with { Revision = 3 }).Digest != digest || loader.PrefetchHits != 1)
                throw new Exception("Stale prefetch committed.");
            loader.Prefetch(offer);
            loader.Cancel();
            if (Await(offer).Digest != digest || loader.PrefetchHits != 1)
                throw new Exception("Cancelled prefetch committed.");
            Console.WriteLine("PASS superseded and cancelled prefetch cannot commit");

            try { Await(offer with { Digest = Guid.NewGuid() }); throw new Exception("Invalid content accepted."); }
            catch (InvalidDataException) { Console.WriteLine("PASS async digest mismatch"); }
            try { Await(offer with { Name = "../Garden" }); throw new Exception("Invalid map name accepted."); }
            catch (InvalidDataException) { Console.WriteLine("PASS traversal rejected"); }
        }
        finally
        {
            File.Delete(path);
            temp.Delete();
        }
    }
}
