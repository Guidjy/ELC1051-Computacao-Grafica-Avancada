using System.Collections.Generic;
using System.IO;
using System.Linq;
using Characters.Combat;
using UnityEditor;
using UnityEngine;

namespace Characters.EditorTools
{
    /// <summary>
    /// Import settings for palette-swap data written by Tools/make_index_textures.py, keyed off the path:
    /// <c>.../PaletteData/Indexed/*_idx.png</c> (R8 index textures: point, linear, uncompressed) and
    /// <c>.../PaletteData/Palettes/*.png</c> (256x1 RGBA palettes: point, uncompressed).
    /// </summary>
    public class PaletteTexturePostprocessor : AssetPostprocessor
    {
        private void OnPreprocessTexture()
        {
            string path = assetPath.Replace('\\', '/');
            bool index = path.Contains("/PaletteData/Indexed/");
            bool palette = path.Contains("/PaletteData/Palettes/");
            if (!index && !palette) return;

            var importer = (TextureImporter)assetImporter;
            importer.textureType = TextureImporterType.Default;
            importer.textureShape = TextureImporterShape.Texture2D;
            importer.sRGBTexture = palette;
            importer.mipmapEnabled = false;
            importer.filterMode = FilterMode.Point;
            importer.wrapMode = TextureWrapMode.Clamp;
            importer.npotScale = TextureImporterNPOTScale.None;
            importer.textureCompression = TextureImporterCompression.Uncompressed;
            importer.alphaSource = palette ? TextureImporterAlphaSource.FromInput : TextureImporterAlphaSource.None;
            importer.isReadable = false;

            var settings = importer.GetDefaultPlatformTextureSettings();
            settings.format = index ? TextureImporterFormat.R8 : TextureImporterFormat.RGBA32;
            settings.textureCompression = TextureImporterCompression.Uncompressed;
            importer.SetPlatformTextureSettings(settings);
        }
    }

    /// <summary>
    /// Wires Aoko's palettes: attaches each character sprite's index texture as its <c>_IndexTex</c> secondary
    /// texture, creates the palette materials and the <see cref="CharacterPalettes"/> asset, and adds a
    /// <see cref="FighterPalette"/> to the prefab. Run Tools/make_index_textures.py first.
    /// Also run as part of Import Aoko Data.
    /// </summary>
    public static class PaletteImporter
    {
        private const string Root = "Assets/Characters/Aoko";
        private const string SpritesFolder = Root + "/Assets/Sprites";
        private const string PaletteDataFolder = Root + "/Assets/PaletteData";
        private const string IndexedFolder = PaletteDataFolder + "/Indexed";
        private const string PalettesFolder = PaletteDataFolder + "/Palettes";
        private const string PalettesAssetPath = Root + "/Data/AokoPalettes.asset";
        private const string CharacterPath = Root + "/Data/AokoData.asset";
        private const string PrefabPath = Root + "/Prefabs/Aoko.prefab";
        private const string ShaderFolder = "Assets/Characters/Shaders";
        private const string SpriteMaterialPath = ShaderFolder + "/PaletteSprite.mat";
        private const string UIMaterialPath = ShaderFolder + "/PaletteUI.mat";
        public const string IndexTextureName = "_IndexTex";

        [MenuItem("Tools/Guidjy Kombat/Import Aoko Palettes")]
        public static void Import()
        {
            AssetDatabase.Refresh();
            if (!AssetDatabase.IsValidFolder(IndexedFolder))
            {
                Debug.LogError($"Palette import: {IndexedFolder} not found. Run Tools/make_index_textures.py first.");
                return;
            }

            int attached = AttachIndexTextures();
            CharacterPalettes palettes = BuildPalettesAsset();

            var character = AssetDatabase.LoadAssetAtPath<CharacterData>(CharacterPath);
            if (character != null && character.palettes != palettes)
            {
                character.palettes = palettes;
                EditorUtility.SetDirty(character);
            }
            WirePrefab(palettes);
            AssetDatabase.SaveAssets();
            Debug.Log($"Palette import: {palettes.Count} palettes, index textures attached to {attached} sprites.");
        }

        private static int AttachIndexTextures()
        {
            var changed = new List<string>();
            foreach (string path in Directory.GetFiles(SpritesFolder, "*.png").Select(p => p.Replace('\\', '/')))
            {
                string name = Path.GetFileNameWithoutExtension(path);
                var index = AssetDatabase.LoadAssetAtPath<Texture2D>($"{IndexedFolder}/{name}_idx.png");
                if (index == null || AssetImporter.GetAtPath(path) is not TextureImporter importer) continue;

                SecondarySpriteTexture[] current = importer.secondarySpriteTextures ?? new SecondarySpriteTexture[0];
                if (current.Length == 1 && current[0].name == IndexTextureName && current[0].texture == index) continue;

                importer.secondarySpriteTextures = new[]
                {
                    new SecondarySpriteTexture { name = IndexTextureName, texture = index },
                };
                changed.Add(path);
            }

            if (changed.Count == 0) return 0;
            try
            {
                AssetDatabase.StartAssetEditing();
                foreach (string path in changed)
                {
                    AssetImporter.GetAtPath(path).SaveAndReimport();
                }
            }
            finally
            {
                AssetDatabase.StopAssetEditing();
            }
            return changed.Count;
        }

        private static CharacterPalettes BuildPalettesAsset()
        {
            var asset = AssetDatabase.LoadAssetAtPath<CharacterPalettes>(PalettesAssetPath);
            if (asset == null)
            {
                asset = ScriptableObject.CreateInstance<CharacterPalettes>();
                AssetDatabase.CreateAsset(asset, PalettesAssetPath);
            }

            asset.palettes = AssetDatabase.FindAssets("t:Texture2D", new[] { PalettesFolder })
                .Select(AssetDatabase.GUIDToAssetPath)
                .OrderBy(p => Path.GetFileNameWithoutExtension(p), System.StringComparer.Ordinal)
                .Select(p => new CharacterPalettes.Entry
                {
                    name = Path.GetFileNameWithoutExtension(p),
                    texture = AssetDatabase.LoadAssetAtPath<Texture2D>(p),
                })
                .ToList();

            Texture2D first = asset.Get(0);
            asset.spriteMaterial = LoadOrCreateMaterial(SpriteMaterialPath, "Guidjy Kombat/Palette Sprite", first);
            asset.uiMaterial = LoadOrCreateMaterial(UIMaterialPath, "Guidjy Kombat/Palette UI", first);
            EditorUtility.SetDirty(asset);
            return asset;
        }

        private static Material LoadOrCreateMaterial(string path, string shaderName, Texture2D palette)
        {
            Shader shader = Shader.Find(shaderName);
            if (shader == null)
            {
                Debug.LogError($"Palette import: shader '{shaderName}' not found.");
                return null;
            }
            var material = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (material == null)
            {
                material = new Material(shader);
                AssetDatabase.CreateAsset(material, path);
            }
            material.shader = shader;
            material.SetTexture("_PaletteTex", palette);
            EditorUtility.SetDirty(material);
            return material;
        }

        private static void WirePrefab(CharacterPalettes palettes)
        {
            GameObject root = PrefabUtility.LoadPrefabContents(PrefabPath);
            try
            {
                if (!root.TryGetComponent(out FighterPalette fighterPalette))
                {
                    fighterPalette = root.AddComponent<FighterPalette>();
                }
                var so = new SerializedObject(fighterPalette);
                so.FindProperty("palettes").objectReferenceValue = palettes;
                so.ApplyModifiedPropertiesWithoutUndo();
                PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }
        }
    }
}
