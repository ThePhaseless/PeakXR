using System;
using System.Collections.Generic;
using PeakXR.Core;
using PeakXR.Sandbox;
using PeakXR.UI.Common;
using PeakXR.UI.Settings;
using Photon.Pun;
using TMPro;
using UnityEngine;

namespace PeakXR.UI.Guide;

/// <summary>
/// The training island in the solo airport: its sand and shape from <see cref="TrainingIsland"/>, and on it the pieces of
/// the title's beach (<see cref="IslandKit"/>), a signpost per lesson and a fire in the middle. It stands in the air over
/// the hall, which the sea hides. Everything hangs under <see cref="Root"/>.
/// </summary>
internal sealed class IslandBuild
{
    /// <summary>Text on wood.</summary>
    private static readonly Color DarkInk = new(0.231f, 0.141f, 0.071f);

    /// <summary>Where a visit begins: by the fire, facing the board there, in the gap between the ways to the first two
    /// stations. Both ways stay free also with the board at its largest text.</summary>
    internal static readonly IslandSpot CampStand = Polar(-30f, 2f, -30f);
    internal static readonly IslandSpot CampBoard = Polar(-30f, 3.6f, 150f);

    private const float Cell = 0.5f;
    private const float SeaSize = 1000f;

    /// <summary>Well before the fire burns out: the portable stove's <c>Campfire.burnsFor</c> is 60 s.</summary>
    private const float RelightSeconds = 30f;
    private const float PostLength = 2.3f;
    private const float PostBuried = 0.5f;
    private const float ArrowHeight = 1.45f;
    private const float ArrowThick = 0.03f;

    private readonly IslandKit kit;
    private readonly List<UnityEngine.Object> owned = new();
    private GameObject fireRoot;
    private Campfire fire;
    private float relightIn;

    /// <summary>The island on show; null without one.</summary>
    internal static Transform Root { get; private set; }

    /// <summary>What the mod's own woodwork on the island is made of.</summary>
    internal static Material Wood { get; private set; }

    /// <summary>The signposts, in the order of <see cref="LessonStation.Existing"/>.</summary>
    internal List<Transform> Posts { get; } = new();

    /// <summary>Everything that could not be put up, for the self-test.</summary>
    internal List<string> Missing { get; } = new();

    internal bool FireLit => fire != null && fire.Lit;

    private IslandBuild(IslandKit kit) => this.kit = kit;

    /// <summary>Puts the island up. The airport must be the scene, in its offline room.</summary>
    internal static IslandBuild Build(IslandKit kit, Transform parent)
    {
        var island = new IslandBuild(kit);
        island.Missing.AddRange(kit.Missing);
        Root = new GameObject("PeakXR_TrainingIsland").transform;
        Root.SetParent(parent, false);
        Wood = Named("M_Wood");
        if (Wood == null)
            Wood = Named("M_Driftwood");
        if (Wood == null)
            Wood = island.Own(RoomProps.Lit(new Color(0.55f, 0.36f, 0.2f)));
        island.Ground();
        island.Sea();
        island.Cliff();
        island.Plants();
        foreach (var lesson in LessonStation.Existing)
            island.Post(LessonTable.Get(lesson));
        island.Fire();
        island.HideMountains();
        Daylight();
        return island;
    }

    /// <summary>The ground at a spot of the island, in the world.</summary>
    internal static Vector3 World(float x, float z) =>
        new(
            TrainingIsland.Centre.X + x,
            TrainingIsland.Centre.Y + TrainingIsland.Height(x, z),
            TrainingIsland.Centre.Z + z
        );

    internal static Vector3 World(IslandSpot spot) => World(spot.X, spot.Z);

    /// <summary>The game's prompt font: TextMeshPro's own may not ship with the game.</summary>
    internal static TMP_FontAsset Font()
    {
        var gui = GUIManager.instance;
        var prompt =
            gui != null && gui.interactName != null
                ? gui.interactName.GetComponentInChildren<TextMeshProUGUI>(true)
                : null;
        return prompt != null ? prompt.font : null;
    }

    internal void Tick(float dt)
    {
        relightIn -= dt;
        if (relightIn <= 0f)
            Light();
    }

    /// <summary>Takes the island down. The fire is the game's network object and goes last, guarded by the caller: the scene
    /// may be half torn down.</summary>
    internal void Destroy()
    {
        foreach (var o in owned)
            if (o != null)
                UnityEngine.Object.Destroy(o);
        if (Root != null)
            UnityEngine.Object.Destroy(Root.gameObject);
        Root = null;
        Wood = null;
    }

    internal void DestroyFire()
    {
        if (fireRoot == null)
            return;
        if (fireRoot.TryGetComponent<PhotonView>(out var view) && view.IsMine)
            PhotonNetwork.Destroy(fireRoot);
        else
            UnityEngine.Object.Destroy(fireRoot);
        fireRoot = null;
    }

    private static IslandSpot Polar(float angle, float distance, float yaw) =>
        new(
            MathF.Sin(angle * Mathf.Deg2Rad) * distance,
            MathF.Cos(angle * Mathf.Deg2Rad) * distance,
            yaw
        );

    private T Own<T>(T made)
        where T : UnityEngine.Object
    {
        owned.Add(made);
        return made;
    }

    // ---- ground and sea ----

    private void Ground()
    {
        int side = Mathf.CeilToInt(2f * TrainingIsland.EdgeRadius / Cell) + 1;
        var points = new Vector3[side * side];
        var uv = new Vector2[points.Length];
        // The game's sand is painted close to white, and its shader multiplies with it.
        var colors = new Color32[points.Length];
        var triangles = new int[6 * (side - 1) * (side - 1)];
        for (int i = 0, t = 0; i < points.Length; i++)
        {
            float x = i % side * Cell - TrainingIsland.EdgeRadius;
            float z = i / side * Cell - TrainingIsland.EdgeRadius;
            points[i] = new Vector3(x, TrainingIsland.Height(x, z), z);
            uv[i] = new Vector2(x, z);
            colors[i] = new Color32(255, 255, 255, 255);
            if (i % side == side - 1 || i / side == side - 1)
                continue;
            triangles[t++] = i;
            triangles[t++] = i + side;
            triangles[t++] = i + 1;
            triangles[t++] = i + 1;
            triangles[t++] = i + side;
            triangles[t++] = i + side + 1;
        }
        var mesh = Own(new Mesh { name = "PeakXR_TrainingGround" });
        mesh.vertices = points;
        mesh.uv = uv;
        mesh.colors32 = colors;
        mesh.triangles = triangles;
        mesh.RecalculateNormals();
        mesh.RecalculateTangents();
        var ground = Solid(
            "PeakXR_TrainingGround",
            mesh,
            kit.Sand != null ? kit.Sand : Own(RoomProps.Lit(new Color(0.93f, 0.82f, 0.6f)))
        );
        ground.layer = LayerMask.NameToLayer("Terrain");
        ground.transform.position = Middle;
        ground.AddComponent<MeshCollider>().sharedMesh = mesh;
    }

    /// <summary>The island's middle at sea level.</summary>
    private static Vector3 Middle =>
        new(TrainingIsland.Centre.X, TrainingIsland.Centre.Y, TrainingIsland.Centre.Z);

    private static GameObject Solid(string name, Mesh mesh, Material material)
    {
        var go = new GameObject(name);
        go.transform.SetParent(Root, false);
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        go.AddComponent<MeshRenderer>().sharedMaterial = material;
        return go;
    }

    private void Sea()
    {
        var sea = GameObject.CreatePrimitive(PrimitiveType.Plane);
        sea.name = "PeakXR_TrainingSea";
        sea.layer = LayerMask.NameToLayer("Water");
        // Whoever falls in sinks, and the run puts them back.
        UnityEngine.Object.Destroy(sea.GetComponent<Collider>());
        sea.transform.SetParent(Root, false);
        sea.transform.position = Middle;
        // The primitive is 10 m wide.
        sea.transform.localScale = Vector3.one * (SeaSize / 10f);
        sea.GetComponent<MeshRenderer>().sharedMaterial =
            kit.Sea != null ? kit.Sea : Own(RoomProps.Lit(new Color(0.2f, 0.55f, 0.6f)));
        if (kit.Waves == null || kit.Waves.clip == null)
            return;
        var waves = sea.AddComponent<AudioSource>();
        waves.clip = kit.Waves.clip;
        waves.outputAudioMixerGroup = kit.Waves.outputAudioMixerGroup;
        waves.volume = 0.3f;
        waves.loop = true;
        waves.Play();
    }

    // ---- what stands on it ----

    /// <summary>A row of the beach's basalt columns before the hill's sheer side. They overlap, and each reaches the ground
    /// behind it, so the sand never shows between them and the top can be walked onto.</summary>
    private void Cliff()
    {
        const int count = 9;
        const float apart = 1.7f;
        const float length = 8.8f;
        for (int i = 0; i < count; i++)
        {
            float along = -5.1f + i * apart;
            var column = kit.Make(IslandKit.Basalt, Root);
            if (column == null)
            {
                column = GameObject.CreatePrimitive(PrimitiveType.Cube).transform;
                column.name = "PeakXR_Training " + IslandKit.Basalt;
                column.SetParent(Root, false);
                column.localScale = new Vector3(1.9f, length, 1.8f);
                column.GetComponent<MeshRenderer>().sharedMaterial = RoomProps.Wall;
            }
            else
                Size(column, length);
            foreach (var part in column.GetComponentsInChildren<Transform>(true))
                part.gameObject.layer = LayerMask.NameToLayer("Map");
            // Six-sided, so every step of 60 degrees shows the hill another face of the same row.
            column.rotation =
                Quaternion.Euler(0f, TrainingIsland.CliffAngle + 60f * (i % 3), 0f)
                * column.rotation;
            var at = OnCliff(TrainingIsland.CliffFace + 0.1f, along);
            // The height behind the face, where the sheer step has ended.
            float top = OnCliff(TrainingIsland.CliffFace + 0.8f, along).y + 0.05f * (i % 4);
            ItemRoom.Drawn(column, Matrix4x4.identity, out var box);
            column.position += new Vector3(
                at.x - box.center.x,
                top - box.max.y,
                at.z - box.center.z
            );
        }
    }

    /// <summary>The ground <paramref name="outward"/> metres toward the cliff and <paramref name="along"/> metres clockwise
    /// of its middle.</summary>
    internal static Vector3 OnCliff(float outward, float along)
    {
        float way = TrainingIsland.CliffAngle * Mathf.Deg2Rad;
        float sin = Mathf.Sin(way),
            cos = Mathf.Cos(way);
        return World(sin * outward + cos * along, cos * outward - sin * along);
    }

    private void Plants()
    {
        // Between the stations, off the ways from the fire and out of the glider's.
        Plant(IslandKit.ThickPalm, 28f, 19f, 9f);
        Plant(IslandKit.CrookedPalm, -31f, 19.5f, 7.5f);
        Plant(IslandKit.ThinPalm, -38f, 21f, 8f);
        Plant(IslandKit.CrookedPalm, -150f, 19.5f, 8f);
        Plant(IslandKit.ThinPalm, 153f, 20f, 8.5f);
        Plant(IslandKit.ThickPalm, -88f, 21.5f, 9f);
        Plant(IslandKit.Bush, 24f, 18f, 1.8f);
        Plant(IslandKit.Bush, -146f, 18.5f, 1.6f);
        Plant(IslandKit.BigGrass, -27f, 18f, 1.6f);
        Plant(IslandKit.BigGrass, 149f, 18.5f, 1.8f);
        Plant(IslandKit.BigGrass, -92f, 17f, 1.5f);
        Plant(IslandKit.SmallGrass, 20f, 17.5f, 0.8f);
        Plant(IslandKit.SmallGrass, -35f, 18f, 0.9f);
        Plant(IslandKit.SmallGrass, 157f, 18f, 0.8f);
        Plant(IslandKit.SmallGrass, -153f, 17.5f, 0.9f);

        Lay(IslandKit.Rock, -28f, 22f, 2.6f, 0.9f);
        Lay(IslandKit.Rock, 157f, 22.5f, 3f, 1f);
        Lay(IslandKit.Rock, 30f, 22.5f, 2.2f, 0.7f);
        Lay(IslandKit.Driftwood, -143f, 20.5f, 4f, 0.1f);
        Lay(IslandKit.Wing, -95f, 20f, 5f, 0.5f);
    }

    /// <summary>A piece that grows out of the ground at its own foot, <paramref name="size"/> metres along its longest
    /// side.</summary>
    private void Plant(string piece, float angle, float radius, float size)
    {
        var made = kit.Make(piece, Root);
        if (made == null)
            return;
        Size(made, size);
        // Its place also turns it, so no two of a kind stand alike.
        made.SetPositionAndRotation(
            World(Polar(angle, radius, 0f)),
            Quaternion.Euler(0f, angle * 7f, 0f)
        );
    }

    /// <summary>A piece that lies on the ground, <paramref name="sunk"/> metres in it.</summary>
    private void Lay(string piece, float angle, float radius, float size, float sunk)
    {
        var made = kit.Make(piece, Root);
        if (made == null)
            return;
        Size(made, size);
        made.rotation = Quaternion.Euler(0f, angle * 7f, 0f) * made.rotation;
        Rest(made, World(Polar(angle, radius, 0f)) + Vector3.down * sunk);
    }

    private static void Size(Transform piece, float size)
    {
        if (ItemRoom.Drawn(piece, Matrix4x4.identity, out var box))
            piece.localScale *= size / Mathf.Max(box.size.x, box.size.y, box.size.z);
    }

    /// <summary>Its lowest drawn point on <paramref name="at"/>, the middle of what it draws over it.</summary>
    private static void Rest(Transform piece, Vector3 at)
    {
        if (ItemRoom.Drawn(piece, Matrix4x4.identity, out var box))
            piece.position += at - new Vector3(box.center.x, box.min.y, box.center.z);
    }

    // ---- signposts ----

    private void Post(Lesson lesson)
    {
        var spot = TrainingIsland.Post(lesson.Id);
        var post = new GameObject("PeakXR_TrainingPost " + lesson.Id).transform;
        post.SetParent(Root, false);
        // Its z is the way of whoever reads it: from the fire outward.
        post.SetPositionAndRotation(World(spot), Quaternion.Euler(0f, spot.Yaw + 180f, 0f));
        Posts.Add(post);

        var log = kit.Make(IslandKit.Driftwood, post);
        if (log != null)
        {
            Stand(log);
            Size(log, PostLength);
            Rest(log, post.position + Vector3.down * PostBuried);
            foreach (var collider in log.GetComponentsInChildren<Collider>(true))
                UnityEngine.Object.Destroy(collider);
        }
        else
            RoomProps.Box(
                post,
                "PeakXR_TrainingPostLog",
                Vector3.up * (PostLength / 2f - PostBuried),
                new Vector3(0.12f, PostLength, 0.12f),
                Wood
            );
        // The log's side toward the reader.
        ItemRoom.Drawn(post, post.worldToLocalMatrix, out var drawn);

        var mesh = Own(ArrowMesh(TrainingIsland.Arrow(lesson.Id)));
        var arrow = Solid("PeakXR_TrainingArrow", mesh, Wood).transform;
        arrow.SetParent(post, false);
        arrow.localPosition = new Vector3(0f, ArrowHeight, drawn.min.z);
        ArrowText(arrow, lesson);
    }

    /// <summary>Turns a long piece upright.</summary>
    private static void Stand(Transform piece)
    {
        var mesh = piece.GetComponentInChildren<MeshFilter>(true);
        if (mesh == null || mesh.sharedMesh == null)
            return;
        var size = mesh.sharedMesh.bounds.size;
        var along =
            size.x > size.y && size.x > size.z ? Vector3.right
            : size.y > size.z ? Vector3.up
            : Vector3.forward;
        piece.rotation =
            Quaternion.FromToRotation(mesh.transform.TransformDirection(along), Vector3.up)
            * piece.rotation;
    }

    /// <summary>The outline as a board <see cref="ArrowThick"/> deep; its front, toward -z, shows the points
    /// clockwise.</summary>
    private static Mesh ArrowMesh(System.Numerics.Vector2[] outline)
    {
        int n = outline.Length;
        var points = new List<Vector3>();
        var triangles = new List<int>();
        for (int side = -1; side <= 1; side += 2)
        {
            int first = points.Count;
            foreach (var p in outline)
                points.Add(new Vector3(p.X, p.Y, side * ArrowThick / 2f));
            for (int i = 1; i < n - 1; i++)
            {
                triangles.Add(first);
                triangles.Add(first + (side < 0 ? i : i + 1));
                triangles.Add(first + (side < 0 ? i + 1 : i));
            }
        }
        for (int i = 0; i < n; i++)
        {
            // Points of its own, so the edge stays sharp in the light.
            int first = points.Count;
            points.Add(points[i]);
            points.Add(points[(i + 1) % n]);
            points.Add(points[n + i]);
            points.Add(points[n + (i + 1) % n]);
            triangles.AddRange(
                new[] { first, first + 2, first + 1, first + 1, first + 2, first + 3 }
            );
        }
        var uv = new List<Vector2>(points.Count);
        foreach (var p in points)
            uv.Add(new Vector2(p.x, p.y + p.z));
        var mesh = new Mesh { name = "PeakXR_TrainingArrow" };
        mesh.SetVertices(points);
        mesh.SetUVs(0, uv);
        mesh.SetTriangles(triangles, 0);
        mesh.RecalculateNormals();
        mesh.RecalculateTangents();
        return mesh;
    }

    private static void ArrowText(Transform arrow, Lesson lesson)
    {
        const float unit = 0.001f;
        const float gap = 30f;
        var field = TrainingIsland.ArrowField(lesson.Id);
        var sign = new GameObject("PeakXR_TrainingArrowText", typeof(RectTransform));
        sign.transform.SetParent(arrow, false);
        GuideStage.WorldSign(sign);
        var size = new Vector2(field.Size.X, field.Size.Y) / unit;
        var rect = (RectTransform)sign.transform;
        rect.sizeDelta = size;
        rect.localScale = Vector3.one * unit;
        rect.SetLocalPositionAndRotation(
            new Vector3(field.Centre.X, field.Centre.Y, -ArrowThick / 2f - 0.004f),
            Quaternion.Euler(0f, 0f, field.Tilt)
        );
        var font = Font();
        float icon = size.y * 0.8f;
        SettingRow.Put(
            LookKit.Icon(rect, lesson.Sprite, lesson.Name, DarkInk, font).rectTransform,
            0f,
            (size.y - icon) / 2f,
            icon,
            icon
        );
        float left = icon + gap;
        Line("Name", lesson.Name, "PEAKXR_TRAINING_" + lesson.Id, 0f, 0.6f);
        Line("Subtitle", lesson.Subtitle, "PEAKXR_TRAINING_SUB_" + lesson.Id, 0.6f, 0.4f);

        void Line(string name, string words, string key, float top, float share)
        {
            var text = LookKit.Text(rect, name, font, 100f, DarkInk, TextAlignmentOptions.Left);
            SettingRow.Put(text.rectTransform, left, top * size.y, size.x - left, share * size.y);
            // As large as its line holds, whatever the font and the language.
            text.enableAutoSizing = true;
            text.fontSizeMin = 20f;
            text.fontSizeMax = share * size.y * 0.85f;
            text.text = Loc.Text(key, words);
        }
    }

    // ---- fire and light ----

    /// <summary>In the wreck's log stack: the real campfire exists in levels only.</summary>
    private void Fire()
    {
        var at = World(0f, 0f);
        fireRoot = PutFire(at);
        fire = fireRoot != null ? fireRoot.GetComponentInChildren<Campfire>() : null;
        if (fire == null)
            Missing.Add("fire");
        Light();
        Logs(at);
    }

    /// <summary>The portable stove's built fire, burning (<c>forceLit</c>), created as its
    /// <c>Constructable.FinishConstruction</c> does (Constructable.cs:158-175); null without one in the game.</summary>
    internal static GameObject PutFire(Vector3 at)
    {
        foreach (var item in SandboxActions.Items)
            if (RoomProps.FireOf(item) is { } prefab)
                return prefab.GetComponent<PhotonView>() != null
                    ? PhotonNetwork.Instantiate(prefab.name, at, Quaternion.identity, 0)
                    : UnityEngine.Object.Instantiate(prefab, at, Quaternion.identity);
        Plugin.Log.LogWarning("[ui.guide] no portable fire in the item database");
        return null;
    }

    /// <summary>The wreck's log stack around a fire at <paramref name="at"/>, or a ring of driftwood.</summary>
    internal GameObject Logs(Vector3 at)
    {
        var stack = new GameObject("PeakXR_TrainingLogs").transform;
        stack.SetParent(Root, false);
        var logs = kit.Make(IslandKit.Logs, stack);
        if (logs != null)
        {
            Rest(logs, at);
            return stack.gameObject;
        }
        for (int i = 0; i < 5; i++)
        {
            var log = kit.Make(IslandKit.Driftwood, stack);
            if (log == null)
                break;
            Size(log, 0.9f);
            float angle = i * 72f;
            log.rotation = Quaternion.Euler(0f, angle, 0f) * log.rotation;
            var off = Polar(angle, 0.7f, 0f);
            Rest(log, at + new Vector3(off.X, 0f, off.Z));
            foreach (var collider in log.GetComponentsInChildren<Collider>(true))
                UnityEngine.Object.Destroy(collider);
        }
        return stack.gameObject;
    }

    private void Light()
    {
        relightIn = RelightSeconds;
        Light(fire);
    }

    /// <summary>Lit, or its burning time started over, without a segment change or a save (<c>LightWithoutReveal</c>,
    /// Campfire.cs:468). A lit fire switches a level's fog mountain on (:478); that is put back.</summary>
    internal static void Light(Campfire fire)
    {
        if (fire == null)
            return;
        float mountain = Shader.GetGlobalFloat("FakeMountainEnabled");
        fire.LightWithoutReveal();
        Shader.SetGlobalFloat("FakeMountainEnabled", mountain);
    }

    /// <summary>The airport's two rings of mountains (Map/mountains, Map/mountains (1)) stand past the fog: white like the
    /// sky, with their edges left as dotted lines over the horizon. They go with the scene, so nothing is put back.</summary>
    private void HideMountains()
    {
        foreach (var name in new[] { "/Map/mountains", "/Map/mountains (1)" })
        {
            var ring = GameObject.Find(name);
            if (ring != null)
                ring.SetActive(false);
            else
                Missing.Add(name);
        }
    }

    /// <summary>Ten in the morning, and it stays so. The airport's manager goes with the scene, so nothing is put
    /// back.</summary>
    private static void Daylight()
    {
        var day = DayNightManager.instance;
        if (day == null)
            return;
        day.timeOfDay = 10f;
        day.dayLengthInMinutes = 1e6f;
    }

    private static Material Named(string name)
    {
        foreach (var material in Resources.FindObjectsOfTypeAll<Material>())
            if (material.name == name)
                return material;
        return null;
    }
}
