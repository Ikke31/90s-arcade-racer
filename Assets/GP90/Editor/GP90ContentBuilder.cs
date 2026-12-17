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
            BuildCar("F40", Root + "/Models/F40/f40.glb", new Quaternion(0f, 0.70710678f, 0.70710678f, 0f));
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log("[GP90] Content build finished.");
        }

        private static void BuildTrack(string name, string modelPath, Vector3 spawn, Quaternion spawnRotation)
        {
            var model = AssetDatabase.LoadAssetAtPath<GameObject>(modelPath);
            if (model == null) { Debug.LogError("[GP90] Track model not found: " + modelPath); return; }

            var root = new GameObject(name);
            var visual = (GameObject)PrefabUtility.InstantiatePrefab(model);
            visual.name = "Visual";
            visual.transform.SetParent(root.transform, false);
            if (modelPath.ToLowerInvariant().EndsWith(".fbx")) AssignFbxMaterials(visual, modelPath);
            int converted = ConvertMaterials(visual, name, false);

            var data = root.AddComponent<GP90TrackData>();
            data.spawnPosition = spawn;
            data.spawnForward = spawnRotation * Vector3.forward;
            data.road = AddCollider(root, name, "Road", 11, "Untagged");      // layer 11 = ground, as on the original track
            AddCollider(root, name, "Offroad", 11, "sand");
            AddCollider(root, name, "Wall", 0, "wall");

            Directory.CreateDirectory(Root + "/Resources/GP90Tracks");
            PrefabUtility.SaveAsPrefabAsset(root, Root + "/Resources/GP90Tracks/" + name + ".prefab");
            Object.DestroyImmediate(root);
            Debug.Log("[GP90] Built track " + name + " (" + converted + " materials converted)");
        }

        private static MeshCollider AddCollider(GameObject root, string track, string kind, int layer, string tag)
        {
            var mesh = AssetDatabase.LoadAssetAtPath<Mesh>(Root + "/Generated/" + track + "/" + track + "_" + kind + "Collider.asset");
            if (mesh == null) { Debug.LogWarning("[GP90] No " + kind + " collider mesh for " + track); return null; }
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

        private static int ConvertMaterials(GameObject visual, string name, bool car)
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
