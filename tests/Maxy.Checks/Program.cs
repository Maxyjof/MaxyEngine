using CubeRun;
using Maxy.Runtime;

using System.Numerics;

var scene = Document.Load(Path.Combine(AppContext.BaseDirectory, "Main.scene"));
using (IGameModule module = new GameModule())
{
    module.Validate(scene);

    for (int iteration = 0; iteration < 20; iteration++)
    {
        using var run = (Run)module.Start(scene);
        void Go(float x, float z)
        {
            for (int i = 0; i < 300; i++)
            {
                var d = new Vector2(x, z) - run.Position;
                if (run.Won || d.Length() < .06f) return;
                run.Step(Vector2.Normalize(d));
            }
            throw new Exception($"Blocked at {run.Position} on way to {x},{z}");
        }
        Go(-5, 4); Go(5, 4); Go(5, 3);
        if (run.Won || run.Collected.Count != 0) throw new Exception("Early exit");
        Go(5, 4); Go(-5, 4); Go(-5, -3); Go(0, -3); Go(0, 2);
        Go(0, -3); Go(4, -3); Go(5, -3); Go(5, 3);
        if (!run.Won) throw new Exception("Exit failed");
    }
    using (var live = (Run)Playback.Start(module, scene))
    {
        live.Step(Vector2.UnitX);
        var liveEdit = new Document(scene.Items.Select(n => n.Kind == "Player"
            ? module.Fields(scene, n).Single().Write(n with { Z = 4 }, 9) : n).ToArray());
        var x = live.Position.X;
        Playback.ApplyEdit(module, live, scene, liveEdit);
        live.Step(Vector2.UnitX);
        if (live.Ticks != 2 || Vector2.Distance(live.Position, new(x + 9f / 60, 4)) > .001f)
            throw new Exception("Live board edit restarted player or failed to update speed");
    }
    using var collision = (Run)module.Start(scene);
    for (int i = 0; i < 36; i++) collision.Step(-Vector2.UnitY);
    for (int i = 0; i < 120; i++) collision.Step(Vector2.UnitX);
    if (collision.Position.X is > -3.35f or < -3.55f) throw new Exception("Collision failed");
    Console.WriteLine($"PASS 20 restarts / locked exit / victory / Jolt collision at {collision.Position}");

    string file = Path.Combine(Path.GetTempPath(), $"maxy-{Guid.NewGuid():N}.scene");
    try
    {
        var speed = CheckSpeed(module, scene, "Player", 5);
        var changed = scene with { Items = scene.Items.Select(n => n.Kind == "Player" ? speed.Write(n, 7) : n).ToArray() };
        changed.Save(file);
        var loaded = Document.Load(file);
        if (speed.Read(loaded.Items.Single(n => n.Kind == "Player")) != 7 || !SameScene(loaded, changed))
            throw new Exception("Scene roundtrip");
        using (var fast = (Run)module.Start(loaded))
        {
            var start = fast.Position;
            for (int i = 0; i < 30; i++) fast.Step(Vector2.UnitX);
            if (Math.Abs(fast.Position.X - start.X - 3.5f) > .05f) throw new Exception("MoveSpeed ignored");
        }
        var items = loaded.Items.ToArray();
        items[0] = items[0] with { X = items[1].X, Z = items[1].Z };
        try { var invalid = loaded with { Items = items }; module.Validate(invalid); invalid.Save(file); throw new Exception("Overlap accepted"); }
        catch (InvalidDataException) { }
        if (!SameScene(Document.Load(file), changed)) throw new Exception("Invalid save overwrote file");
        var json = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(file))!.AsObject();
        if (json.ContainsKey("Speed")) throw new Exception("Unexpected global speed");
        json["Items"]![0]!["Parameters"]![speed.Key] = speed.Max + 1;
        File.WriteAllText(file, json.ToJsonString());
        try { Document.Load(file, module); throw new Exception("Invalid player speed accepted"); }
        catch (InvalidDataException) { }
        Console.WriteLine("PASS scene save / reload / reject overlap / player speed bounds");
    }
    finally { File.Delete(file); }

    var withExtra = scene with { Items = [.. scene.Items, new Node("Extra", "Gem", 2, -4, Script: "Spin")] };
    using (var extra = (Run)module.Start(withExtra))
    {
        extra.Step(Vector2.Zero);
        if (withExtra.Items.Count(i => i.Kind == "Gem") != 4 || extra.Scripts.Count != 4 || extra.Scripts[withExtra.Items[^1].Id].Angle <= 0)
            throw new Exception("Script binding or gem count failed");
    }
    var enlarged = scene with { Items = scene.Items.Select(i => i.Name == "Pillar 01" ? i with { Scale = 1.5f, Yaw = 45 } : i).ToArray() };
    using (var hit = (Run)module.Start(enlarged))
    {
        for (int i = 0; i < 36; i++) hit.Step(-Vector2.UnitY);
        for (int i = 0; i < 80; i++) hit.Step(Vector2.UnitX);
        if (hit.Position.X > -3.8f) throw new Exception("Transformed collider mismatch");
    }
    Console.WriteLine("PASS script catalog / variable gem count / rotated scaled obstacle");

    foreach (var prefab in module.Prefabs)
    {
        var preview = new Document([new Node(prefab.Kind, prefab.Kind)]);
        var mesh = module.Build(preview, null, 0, true);
        if (mesh.Count == 0 || mesh.Count % 3 != 0) throw new Exception($"No preview for {prefab.Kind}");
    }
    var parent = new Node("Parent", "Cube", 1, -2, Yaw: 32, Scale: .7f, Roll: 17, ScaleZ: 2);
    var child = new Node("Child", "Cube", 2, 1, Y: .3f, Pitch: 20, ScaleY: .8f) { Parent = parent.Id };
    var linked = scene with { Items = [.. scene.Items, child, parent] };
    using var session = module.Start(linked);
    var edit = module.Build(linked, null, 0, false).ToArray();
    var play = module.Build(linked, session, 0, false);
    if (edit.Length != play.Count) throw new Exception("Editor/player triangle count mismatch");
    for (int i = 0; i < edit.Length; i++)
        if (Vector3.Distance(edit[i].Position, play[i].Position) > .0001f)
            throw new Exception($"Editor/player transform mismatch at vertex {i}");
    Console.WriteLine($"PASS prefab previews / nested transforms / {play.Count / 3} triangles");
}
for (int i = 0; i < 3; i++)
{
    using IGameModule reloaded = new GameModule();
    using var session = reloaded.Start(scene);
    session.Step(Vector2.UnitX);
    if (session.Result != null || !session.Hud.Contains("0 / 3")) throw new Exception("Reloaded session invalid");
}
Console.WriteLine("PASS dispose and reopen Cube Run module");

using (IGameModule yard = new PhysicsPlayground.GameModule())
{
    var port = Document.Load(Path.Combine(AppContext.BaseDirectory, "Playground.scene"));
    CheckSpeed(yard, port, "Driver", 8);
    var shapes = (ISceneGeometry)yard;
    var truck = port.Items.Single(n => n.Kind == "Driver");
    var cargo = new Node("Cargo", "Amber", Y: 2, Yaw: 18, Pitch: 12, Roll: -8, Scale: 1.25f, ScaleY: .6f, ScaleZ: .8f);
    var airborne = new Document([truck, cargo]);
    var stacked = new Document([truck, cargo with { Y = 0, Pitch = 0, Roll = 0 }, new Node("Top", "Amber", Y: 2)]);
    yard.Validate(stacked);
    void Reject(Node invalid)
    {
        try { yard.Validate(new Document([truck, stacked.Items[1], invalid])); }
        catch (InvalidDataException) { return; }
        throw new Exception($"Invalid cargo accepted: {invalid.Name}");
    }
    Reject(new Node("Overlap", "Amber", Y: 1, Yaw: 45));
    Reject(new Node("Below ground", "Amber", X: 4, Roll: 20));
    Reject(new Node("Dock edge", "Amber", X: 6.4f, ScaleZ: 2, Yaw: 90));
    using (var dropping = Playback.Start(yard, airborne))
    {
        void CheckMesh(Document doc)
        {
            var editVertices = shapes.WorldVertices(doc, null, 0, 1);
            var playVertices = shapes.WorldVertices(doc, dropping, 0, 1);
            if (editVertices.Length == 0 || playVertices.Length != editVertices.Length ||
                editVertices.Zip(playVertices).Any(v => Vector3.Distance(v.First.Position, v.Second.Position) > .0001f))
                throw new Exception("Cargo edit and physics meshes differ");
        }
        CheckMesh(airborne);
        var resized = new Document([truck, cargo with { Pitch = 0, Roll = 0, Scale = 1.5f, ScaleY = .4f, ScaleZ = .7f }]);
        Playback.ApplyEdit(yard, dropping, airborne, resized);
        CheckMesh(resized);
        for (int tick = 0; tick < 45; tick++) dropping.Step(Vector2.Zero);
        var landed = shapes.WorldVertices(resized, dropping, 0, 1);
        var full = Playback.Build(yard, resized, dropping, 0).ToHashSet();
        if (landed.Min(v => v.Position.Y) is < -.05f or > .2f || !landed.All(full.Contains))
            throw new Exception("Live cargo selection did not match Jolt world");
        var debug = (IPhysicsDebug)Playback.VisualState(resized, dropping).Game!;
        if (debug.BodyCount(cargo.Id) != 2 || debug.BodyCount(truck.Id) != 1 || debug.BodyCount(Guid.Empty) != 0 ||
            debug.ReadBody(truck.Id, 0).CanEdit) throw new Exception("Physics inspector target mapping");
        var first = debug.ReadBody(cargo.Id, 0);
        var second = debug.ReadBody(cargo.Id, 1);
        if (!second.CanEdit || Vector3.Distance(second.HalfExtents, resized.Items[1].Scaling * .45f) > 1e-5f)
            throw new Exception("Incorrect collision extents");
        void InvalidPose(Vector3 p, Vector3 v)
        {
            try { debug.SetBody(cargo.Id, 1, p, v); }
            catch (InvalidDataException) { return; }
            throw new Exception("Invalid physics debug mutation accepted");
        }
        InvalidPose(first.Position, Vector3.Zero);
        InvalidPose(new Vector3(0, -2, 0), Vector3.Zero);
        InvalidPose(new Vector3(float.NaN, 0, 0), Vector3.Zero);
        InvalidPose(second.Position, new Vector3(0, 31, 0));
        if (debug.ReadBody(cargo.Id, 1) != second) throw new Exception("Invalid debug edit changed the simulation");
        var lifted = second.Position + Vector3.UnitY;
        debug.SetBody(cargo.Id, 1, lifted, Vector3.UnitX);
        var movedBody = debug.ReadBody(cargo.Id, 1);
        if (movedBody.Position != lifted || movedBody.Velocity != Vector3.UnitX || first != debug.ReadBody(cargo.Id, 0))
            throw new Exception("Physics edit failed or moved another body");
        debug.SetBody(cargo.Id, 1, second.Position, second.Velocity);
        if (debug.ReadBody(cargo.Id, 1) != second) throw new Exception("Restore failed");
        Console.WriteLine("PASS per-body inspection, world pose and velocity changes, isolation, validation and restore");
        Console.WriteLine("PASS 3D dock validation, XYZ scale/rotation, live resize, Jolt drop, dynamic selection mesh");
    }
    using var session = Playback.Start(yard, port);
    session.Step(Vector2.UnitX);
    var moved = new Document(port.Items.Select(n => n.Kind == "Driver"
        ? yard.Fields(port, n).Single().Write(n with { X = -1 }, 6)
        : n.Name == "Port A1" ? n with { Scale = .65f, Yaw = 15 } : n).ToArray());
    Playback.ApplyEdit(yard, session, port, moved);
    var mesh = Playback.Build(yard, moved, session, 0).ToArray();
    session.Step(Vector2.UnitX);
    var updated = Playback.Build(yard, moved, session, 0);
    if (!updated.Zip(mesh).Any(v => Math.Abs(v.First.Position.X - v.Second.Position.X - .1f) < .001f))
        throw new Exception("Live driver edit failed");
    Playback.ApplyEdit(yard, session, moved, port);
    session.Step(Vector2.UnitX);
}

using (IGameModule sandbox = new Sandbox.GameModule())
{
    var gallery = Document.Load(Path.Combine(AppContext.BaseDirectory, "Sandbox.scene"));
    CheckSpeed(sandbox, gallery, "Visitor", 4.5f);
    var copy = new Node("Second", "Visitor");
    var two = new Document([.. gallery.Items, copy]);
    if (!sandbox.Fields(two, copy).Select(f => f.Key).SequenceEqual(["Metallic", "Roughness"]))
        throw new Exception("Uncontrolled visitor should only expose surface controls");
    var actor = gallery.Items.Single(n => n.Kind == "Visitor");
    var single = new Document([actor]);
    using (var walk = Playback.Start(sandbox, single))
    {
        walk.Step(Vector2.UnitX);
        var speed = sandbox.Fields(single, actor).Single(f => f.Key == "MoveSpeed");
        var faster = new Document([speed.Write(actor, 12)]);
        Playback.ApplyEdit(sandbox, walk, single, faster);
        var start = Playback.Build(sandbox, faster, walk, 0)[^1].Position;
        walk.Step(Vector2.UnitX);
        if (Math.Abs(Playback.Build(sandbox, faster, walk, 0)[^1].Position.X - start.X - .2f) > .001f)
            throw new Exception("Live visitor speed ignored");
    }
    Console.WriteLine("PASS live edits in Cube Run, Physics Playground and Sandbox");
    var still = new Document([new Node("Exhibit", "Torus")]);
    using var session = sandbox.Start(still);
    var before = sandbox.Build(still, session, 0, true).ToArray();
    session.Step(Vector2.UnitX);
    if (!before.SequenceEqual(sandbox.Build(still, session, 0, true))) throw new Exception("Moved non-visitor");
    if (before.Any(v => v.Metallic != 0 || v.Roughness != .7f)) throw new Exception("Wrong default material");
    var sphere = new Node("Sample", "Sphere", ScaleY: 2f, ScaleZ: .5f);
    var sample = new Document([sphere]);
    var surface = sandbox.Fields(sample, sphere);
    foreach (var field in surface)
    {
        foreach (var invalid in new[] { -.01f, 1.01f })
        {
            var bad = sphere with { Parameters = new() { [field.Key] = invalid } };
            try { sandbox.Validate(new Document([bad])); throw new Exception($"Accepted {field.Key} = {invalid}"); }
            catch (InvalidDataException) { }
        }
    }
    var metal = surface.Single(f => f.Key == "Metallic").Write(sphere, 1);
    var polished = surface.Single(f => f.Key == "Roughness").Write(metal, .125f);
    var edited = new Document([polished]);
    using var play = Playback.Start(sandbox, sample);
    Playback.ApplyEdit(sandbox, play, sample, edited);
    var geometry = ((ISceneGeometry)sandbox).WorldVertices(edited, null, 0, 0);
    var runtime = Playback.Build(sandbox, edited, play, 0);
    if (geometry.Length == 0 || !runtime.TakeLast(geometry.Length).SequenceEqual(geometry) ||
        !sandbox.Build(edited, null, 0, true).SequenceEqual(geometry))
        throw new Exception("Sandbox preview, picking and game vertices disagree");
    foreach (var vertex in geometry)
    {
        var expected = Vector3.Normalize((vertex.Position - new Vector3(0, 1.1f, 0)) / (sphere.Scaling * sphere.Scaling));
        if (vertex.Metallic != 1 || vertex.Roughness != .125f || !(Vector3.Distance(expected, vertex.Normal) < .0001f))
            throw new Exception("Edited material or transformed sphere normal was lost");
    }
    Console.WriteLine("PASS Sandbox material defaults, bounds, live updates and nonuniform normals");
}
Console.WriteLine("PASS module speed fields / invalid values / stationary exhibits");

static ObjectField CheckSpeed(IGameModule module, Document doc, string kind, float expected)
{
    module.Validate(doc);
    var actor = doc.Items.Single(n => n.Kind == kind);
    var field = doc.Items.SelectMany(n => module.Fields(doc, n)).Single(f => f.Key == "MoveSpeed");
    if (module.Fields(doc, actor).Single(f => f.Key == "MoveSpeed") != field || actor.Parameters[field.Key] != expected
        || field.Read(actor with { Parameters = new() }) != expected) throw new Exception($"Invalid {kind} controls");
    var invalid = actor with { Parameters = new() { [field.Key] = field.Max + 1 } };
    try
    {
        module.Validate(doc with { Items = doc.Items.Select(n => n.Id == actor.Id ? invalid : n).ToArray() });
        throw new Exception($"Invalid {kind} speed accepted");
    }
    catch (InvalidDataException) { }
    return field;
}

static bool SameScene(Document left, Document right) =>
    System.Text.Json.JsonSerializer.Serialize(left.Items) == System.Text.Json.JsonSerializer.Serialize(right.Items);
