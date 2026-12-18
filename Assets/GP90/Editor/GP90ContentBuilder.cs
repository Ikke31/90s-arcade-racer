using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.Experimental.Rendering;

namespace GP90.EditorTools
{
    /// <summary>
    /// Builds the prefabs for added tracks and the added car body from their source models.
    /// Materials are converted to the shaders the original stage uses (URP Simple Lit for the track,
    /// URP Lit for the car), so the added content is lit and post-processed the same way.
    /// </summary>
    public static class GP90ContentBuilder
    {
        private const string Root = "Assets/GP90";

        [MenuItem("GP90/Rebuild Added Tracks And Car")]
        public static void BuildAll()
        {
            BuildTrack("Suzuka", Root + "/Models/Suzuka/suzuka.glb", new Vector3(-502.7379f, 4.991288f, 174.12726f), Quaternion.identity);
            BuildTrack("COTA", Root + "/Models/COTA/cota.fbx", new Vector3(-849.2514f, 10.290645f, -505.86746f), new Quaternion(0f, 0.6051143f, 0f, 0.79613864f));
            BuildDaytona();
            BuildCar("F40", Root + "/Models/F40/f40.glb", new Quaternion(0f, 0.70710678f, 0.70710678f, 0f));
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log("[GP90] Content build finished.");
        }

        // Daytona comes from a ripped .blend. Its colliders and start point are made in Blender
        // (Tools/daytona_blender_build.py) and exported next to the visual model as Daytona_colliders.glb:
        // meshes Road / Pit / Offroad / Wall / WallAI and two markers, Spawn and SpawnAhead (the driving direction).
        [MenuItem("GP90/Rebuild Daytona Only")]
        public static void BuildDaytona()
        {
            Vector3 spawn, ahead;
            Vector3[] aiLine;
            if (!ExtractColliders("Daytona", Root + "/Models/Daytona/Daytona_colliders.glb", out spawn, out ahead, out aiLine)) return;
            BuildTrack("Daytona", Root + "/Models/Daytona/Daytona.glb", spawn, Quaternion.LookRotation(ahead - spawn), true, aiLine);
            AssetDatabase.SaveAssets();
        }

        // Bakes each collider mesh of the model into Generated/<track>/<track>_<Kind>Collider.asset, in the
        // model's own space (the same space as the visual model, which is exported from the same scene).
        private static bool ExtractColliders(string track, string modelPath, out Vector3 spawn, out Vector3 ahead, out Vector3[] aiLine)
        {
            spawn = ahead = Vector3.zero;
            aiLine = null;
            var model = AssetDatabase.LoadAssetAtPath<GameObject>(modelPath);
            if (model == null) { Debug.LogError("[GP90] Collider model not found: " + modelPath); return false; }
            var inst = Object.Instantiate(model);
            inst.transform.position = Vector3.zero;
            inst.transform.rotation = Quaternion.identity;
            inst.transform.localScale = Vector3.one;
            string folder = Root + "/Generated/" + track;
            Directory.CreateDirectory(folder);
            bool ok = true;
            foreach (string kind in new[] { "Road", "Pit", "Offroad", "Wall", "WallAI" })
            {
                MeshFilter mf = null;
                foreach (MeshFilter f in inst.GetComponentsInChildren<MeshFilter>(true))
                    if (f.name == kind || f.sharedMesh != null && f.sharedMesh.name == kind) { mf = f; break; }
                if (mf == null) { Debug.LogError("[GP90] " + modelPath + " has no " + kind + " mesh"); ok = false; continue; }
                Matrix4x4 m = mf.transform.localToWorldMatrix;
                Mesh src = mf.sharedMesh;
                var verts = src.vertices;
                for (int i = 0; i < verts.Length; i++) verts[i] = m.MultiplyPoint3x4(verts[i]);
                var mesh = new Mesh { name = track + "_" + kind + "Collider", indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
                mesh.vertices = verts;
                mesh.triangles = src.triangles;
                mesh.RecalculateBounds();
                mesh.RecalculateNormals();
                string path = folder + "/" + track + "_" + kind + "Collider.asset";
                AssetDatabase.DeleteAsset(path);
                AssetDatabase.CreateAsset(mesh, path);
            }
            Transform s = FindDeep(inst.transform, "Spawn"), a = FindDeep(inst.transform, "SpawnAhead");
            if (s == null || a == null) { Debug.LogError("[GP90] " + modelPath + " has no Spawn/SpawnAhead markers"); ok = false; }
            else { spawn = s.position; ahead = a.position; }
            // optional hand-drawn racing line: markers AI_000, AI_001, ... in driving order
            var marks = new List<Transform>();
            foreach (Transform t in inst.GetComponentsInChildren<Transform>(true))
                if (t.name.StartsWith("AI_") && t.name.Length > 3 && char.IsDigit(t.name[3])) marks.Add(t);
            marks.Sort((x, y) => string.CompareOrdinal(x.name, y.name));
            if (marks.Count >= 8) aiLine = marks.ConvertAll(t => t.position).ToArray();
            Object.DestroyImmediate(inst);
            Debug.Log("[GP90] Colliders for " + track + ": spawn " + spawn.ToString("0.0") + " ahead " + ahead.ToString("0.0")
                      + (aiLine != null ? ", drawn AI line with " + aiLine.Length + " points" : ", no drawn AI line (the line is traced)"));
            return ok;
        }

        private static Transform FindDeep(Transform t, string name)
        {
            if (t.name == name) return t;
            foreach (Transform c in t) { Transform r = FindDeep(c, name); if (r != null) return r; }
            return null;
        }

        private static void BuildTrack(string name, string modelPath, Vector3 spawn, Quaternion spawnRotation, bool doubleSided = false, Vector3[] aiLine = null)
        {
            var model = AssetDatabase.LoadAssetAtPath<GameObject>(modelPath);
            if (model == null) { Debug.LogError("[GP90] Track model not found: " + modelPath); return; }

            var root = new GameObject(name);
            var visual = (GameObject)PrefabUtility.InstantiatePrefab(model);
            visual.name = "Visual";
            visual.transform.SetParent(root.transform, false);
            if (modelPath.ToLowerInvariant().EndsWith(".fbx")) AssignFbxMaterials(visual, modelPath);
            int converted = ConvertMaterials(visual, name, false, doubleSided);

            var data = root.AddComponent<GP90TrackData>();
            data.spawnPosition = spawn;
            data.spawnForward = spawnRotation * Vector3.forward;
            data.aiLine = aiLine;
            data.road = AddCollider(root, name, "Road", 11, "Untagged");      // layer 11 = ground, as on the original track
            AddCollider(root, name, "Pit", 11, "Untagged", true);              // drivable, but not traced for the racing line
            AddCollider(root, name, "Offroad", 11, "sand");
            AddCollider(root, name, "Wall", 0, "wall");
            // The AI cars' bodies (layer "enemy") ignore walls on Default and do not brake for corners on added
            // tracks, so they would run wide off the road. An optional tall barrier round the asphalt on layer 21
            // ("player_parent": collides with "enemy" but not with the player's body) keeps them on it.
            AddCollider(root, name, "WallAI", 21, "Untagged", true);

            Directory.CreateDirectory(Root + "/Resources/GP90Tracks");
            PrefabUtility.SaveAsPrefabAsset(root, Root + "/Resources/GP90Tracks/" + name + ".prefab");
            Object.DestroyImmediate(root);
            Debug.Log("[GP90] Built track " + name + " (" + converted + " materials converted)");
        }

        private static MeshCollider AddCollider(GameObject root, string track, string kind, int layer, string tag, bool optional = false)
        {
            var mesh = AssetDatabase.LoadAssetAtPath<Mesh>(Root + "/Generated/" + track + "/" + track + "_" + kind + "Collider.asset");
            if (mesh == null) { if (!optional) Debug.LogWarning("[GP90] No " + kind + " collider mesh for " + track); return null; }
            var go = new GameObject(kind);
            go.transform.SetParent(root.transform, false);
            go.layer = layer;
            go.tag = tag;
            var collider = go.AddComponent<MeshCollider>();
            collider.sharedMesh = mesh;
            return collider;
        }

        private static void BuildCar(string name, string modelPath, Quaternion modelRotation)
        {
            var model = AssetDatabase.LoadAssetAtPath<GameObject>(modelPath);
            if (model == null) { Debug.LogError("[GP90] Car model not found: " + modelPath); return; }
            var root = new GameObject(name);
            var visual = (GameObject)PrefabUtility.InstantiatePrefab(model);
            visual.transform.SetParent(root.transform, false);
            visual.transform.localRotation = modelRotation; // nose towards +Z
            int converted = ConvertMaterials(visual, name, true);
            Directory.CreateDirectory(Root + "/Resources/GP90Cars");
            PrefabUtility.SaveAsPrefabAsset(root, Root + "/Resources/GP90Cars/" + name + ".prefab");
            Object.DestroyImmediate(root);
            Debug.Log("[GP90] Built car " + name + " (" + converted + " materials converted)");
        }

        // ------------------------------------------------------------------ FBX material links

        // Some ASCII FBX files link materials to objects without a per-polygon material layer, so Unity imports
        // everything with one default material. Read the links (object -> material -> texture file) from the
        // file and give each renderer a plain source material; ConvertMaterials then turns those into the
        // stage's shader like any other.
        private static void AssignFbxMaterials(GameObject visual, string fbxPath)
        {
            string text = File.ReadAllText(fbxPath);
            if (text.StartsWith("Kaydara FBX Binary")) return;
            var models = new Dictionary<long, string>();
            var mats = new Dictionary<long, string>();
            var texs = new Dictionary<long, string>();
            foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(text, "^\\s*Model: (-?\\d+), \"Model::([^\"]*)\"", System.Text.RegularExpressions.RegexOptions.Multiline))
                models[long.Parse(m.Groups[1].Value)] = m.Groups[2].Value;
            foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(text, "^\\s*Material: (-?\\d+), \"Material::([^\"]*)\"", System.Text.RegularExpressions.RegexOptions.Multiline))
                mats[long.Parse(m.Groups[1].Value)] = m.Groups[2].Value;
            foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(text, "^\\s*Texture: (-?\\d+), \"Texture::([^\"]*)\"[^{]*\\{(.*?)\\n\\s*\\}",
                         System.Text.RegularExpressions.RegexOptions.Multiline | System.Text.RegularExpressions.RegexOptions.Singleline))
            {
                var rf = System.Text.RegularExpressions.Regex.Match(m.Groups[3].Value, "RelativeFilename: \"([^\"]*)\"");
                texs[long.Parse(m.Groups[1].Value)] = rf.Success ? rf.Groups[1].Value : m.Groups[2].Value;
            }
            var matTex = new Dictionary<long, string>();
            var modelMat = new Dictionary<long, long>();
            foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(text, "C: \"O[OP]\",(-?\\d+),(-?\\d+)"))
            {
                long child = long.Parse(m.Groups[1].Value), parent = long.Parse(m.Groups[2].Value);
                if (texs.ContainsKey(child) && mats.ContainsKey(parent) && !matTex.ContainsKey(parent)) matTex[parent] = texs[child];
                else if (mats.ContainsKey(child) && models.ContainsKey(parent) && !modelMat.ContainsKey(parent)) modelMat[parent] = child;
            }
            var byModel = new Dictionary<string, long>();
            foreach (var kv in modelMat) if (!byModel.ContainsKey(models[kv.Key])) byModel[models[kv.Key]] = kv.Value;

            string dir = Path.GetDirectoryName(fbxPath).Replace('\\', '/');
            var cache = new Dictionary<long, Material>();
            int assigned = 0, missing = 0;
            foreach (Renderer r in visual.GetComponentsInChildren<Renderer>(true))
            {
                long id;
                if (!byModel.TryGetValue(r.gameObject.name, out id)) continue;
                Material mat;
                if (!cache.TryGetValue(id, out mat))
                {
                    mat = new Material(Shader.Find("Universal Render Pipeline/Simple Lit")) { name = mats[id] };
                    string file;
                    Texture2D tex = matTex.TryGetValue(id, out file) ? AssetDatabase.LoadAssetAtPath<Texture2D>(dir + "/" + Path.GetFileName(file)) : null;
                    if (tex == null && file != null) missing++;
                    mat.SetTexture("_BaseMap", tex);
                    cache[id] = mat;
                }
                Material[] arr = r.sharedMaterials;
                for (int i = 0; i < arr.Length; i++) arr[i] = mat;
                r.sharedMaterials = arr;
                assigned++;
            }
            Debug.Log("[GP90] FBX material links: " + byModel.Count + " objects, " + cache.Count + " materials, " + assigned + " renderers assigned, " + missing + " textures missing");
        }

        // ------------------------------------------------------------------ materials

        private static readonly string[] TextureProps = { "_BaseMap", "baseColorTexture", "_MainTex", "baseColorTexture_ST" };
        private static readonly string[] ColorProps = { "_BaseColor", "baseColorFactor", "_Color" };
        private static readonly string[] CutoutHints = { "tree", "fence", "crowd", "bush", "shrub", "net", "flag", "people", "spectator", "grate", "wire", "leaf", "foliage", "plant", "alpha", "grassoutter", "rail", "branding" };

        private static int ConvertMaterials(GameObject visual, string name, bool car, bool doubleSided = false)
        {
            string folder = Root + "/Generated/" + name + "/Materials";
            if (AssetDatabase.IsValidFolder(folder)) AssetDatabase.DeleteAsset(folder);
            Directory.CreateDirectory(folder);
            AssetDatabase.Refresh();

            Shader shader = Shader.Find(car ? "Universal Render Pipeline/Lit" : "Universal Render Pipeline/Simple Lit");
            var map = new Dictionary<Material, Material>();
            var usedNames = new HashSet<string>();
            foreach (Renderer r in visual.GetComponentsInChildren<Renderer>(true))
            {
                Material[] mats = r.sharedMaterials;
                for (int i = 0; i < mats.Length; i++)
                {
                    Material src = mats[i];
                    if (src == null) continue;
                    Material dst;
                    if (!map.TryGetValue(src, out dst))
                    {
                        dst = Convert(src, shader, car);
                        if (doubleSided) dst.SetFloat("_Cull", 0f); // ripped meshes: walls and props have mixed winding
                        string file = string.Join("_", src.name.Split(Path.GetInvalidFileNameChars()));
                        if (file.Length == 0) file = "material";
                        string unique = file;
                        for (int n = 2; !usedNames.Add(unique.ToLowerInvariant()); n++) unique = file + "_" + n;
                        AssetDatabase.CreateAsset(dst, folder + "/" + unique + ".mat");
                        map[src] = dst;
                    }
                    mats[i] = dst;
                }
                r.sharedMaterials = mats;
            }
            return map.Count;
        }

        private static Material Convert(Material src, Shader shader, bool car)
        {
            var m = new Material(shader) { name = src.name };

            Texture tex = null;
            foreach (string p in TextureProps)
                if (src.HasProperty(p) && src.GetTexture(p) != null) { tex = src.GetTexture(p); break; }
            Color color = Color.white;
            foreach (string p in ColorProps)
                if (src.HasProperty(p)) { color = src.GetColor(p); break; }
            m.SetTexture("_BaseMap", tex);
            m.SetColor("_BaseColor", color);

            bool hasAlpha = tex != null && GraphicsFormatUtility.HasAlphaChannel(tex.graphicsFormat);
            string lower = (src.name + " " + (tex != null ? tex.name : "")).ToLowerInvariant();
            bool hinted = false;
            foreach (string h in CutoutHints) if (lower.Contains(h)) hinted = true;
            bool srcCutout = src.IsKeywordEnabled("_ALPHATEST_ON") || (src.renderQueue >= 2450 && src.renderQueue < 3000) || (src.HasProperty("_Mode") && Mathf.Approximately(src.GetFloat("_Mode"), 1f));
            bool srcBlend = src.renderQueue >= 3000 || (src.HasProperty("_Mode") && src.GetFloat("_Mode") > 1.5f) || color.a < 0.99f;

            if (car && srcBlend)
            {
                // glass: alpha blended
                m.SetFloat("_Surface", 1f);
                m.SetFloat("_Blend", 0f);
                m.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
                m.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
                m.SetFloat("_ZWrite", 0f);
                m.SetOverrideTag("RenderType", "Transparent");
                m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                m.renderQueue = 3000;
            }
            else if (srcCutout || (!car && srcBlend) || (hasAlpha && hinted))
            {
                // foliage, fences, crowds: cut-out, visible from both sides
                m.SetFloat("_AlphaClip", 1f);
                m.SetFloat("_Cutoff", 0.5f);
                m.SetFloat("_Cull", 0f);
                m.EnableKeyword("_ALPHATEST_ON");
                m.SetOverrideTag("RenderType", "TransparentCutout");
                m.renderQueue = 2450;
            }

            if (car)
            {
                float metallic = src.HasProperty("metallicFactor") ? src.GetFloat("metallicFactor") : (src.HasProperty("_Metallic") ? src.GetFloat("_Metallic") : 0f);
                float roughness = src.HasProperty("roughnessFactor") ? src.GetFloat("roughnessFactor") : 0.5f;
                m.SetFloat("_Metallic", metallic);
                m.SetFloat("_Smoothness", Mathf.Clamp01(1f - roughness));
                Texture normal = src.HasProperty("normalTexture") ? src.GetTexture("normalTexture") : (src.HasProperty("_BumpMap") ? src.GetTexture("_BumpMap") : null);
                if (normal != null) { m.SetTexture("_BumpMap", normal); m.EnableKeyword("_NORMALMAP"); }
            }
            else
            {
                m.SetColor("_SpecColor", Color.black); // matte, like the original track
            }
            return m;
        }
    }
}
