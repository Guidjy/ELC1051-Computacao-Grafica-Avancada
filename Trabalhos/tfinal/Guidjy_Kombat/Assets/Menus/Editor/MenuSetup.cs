using System.Linq;
using Characters.Combat;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Menus.EditorTools
{
    /// <summary>
    /// Tools > Guidjy Kombat > Setup Menus: sets the import settings of the menu art and music, (re)creates
    /// Assets/Menus/Menus.unity (a camera and the <see cref="MenusRoot"/> bootstrap; the UI is built from code)
    /// and puts it first in the build, followed by the fight scene.
    /// The currently open scenes are left alone.
    /// </summary>
    public static class MenuSetup
    {
        private const string ScenePath = "Assets/Menus/Menus.unity";
        private const string FightScenePath = "Assets/Stages/TohnoMansion/TohnoMansion.unity";
        private const string MainBackgroundPath = "Assets/Menus/Main/Images/Background.png";
        private const string SelectBackgroundPath = "Assets/Menus/CharacterSelect/Images/Background.png";
        private const string MusicPath = "Assets/Menus/Music/main_theme.wav";
        private const string CharacterPath = "Assets/Characters/Aoko/Data/AokoData.asset";

        [MenuItem("Tools/Guidjy Kombat/Setup Menus")]
        public static void Setup()
        {
            ImportBackground(MainBackgroundPath);
            ImportBackground(SelectBackgroundPath);
            ImportMusic();
            CreateScene();
            SetBuildScenes();
            Debug.Log($"Menus: {ScenePath} created and set as the first scene of the build.");
        }

        private static void ImportBackground(string path)
        {
            if (AssetImporter.GetAtPath(path) is not TextureImporter importer) return;
            if (importer.textureType == TextureImporterType.Sprite && importer.maxTextureSize >= 4096) return;
            importer.textureType = TextureImporterType.Sprite;
            importer.spriteImportMode = SpriteImportMode.Single;
            importer.mipmapEnabled = true;
            importer.maxTextureSize = 4096;
            importer.textureCompression = TextureImporterCompression.CompressedHQ;
            importer.SaveAndReimport();
        }

        private static void ImportMusic()
        {
            if (AssetImporter.GetAtPath(MusicPath) is not AudioImporter importer) return;
            AudioImporterSampleSettings settings = importer.defaultSampleSettings;
            if (settings.loadType == AudioClipLoadType.Streaming) return;
            settings.loadType = AudioClipLoadType.Streaming;
            settings.compressionFormat = AudioCompressionFormat.Vorbis;
            settings.quality = 0.7f;
            importer.defaultSampleSettings = settings;
            importer.SaveAndReimport();
        }

        private static void CreateScene()
        {
            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
            try
            {
                var cameraGo = new GameObject("Main Camera") { tag = "MainCamera" };
                var camera = cameraGo.AddComponent<Camera>();
                camera.clearFlags = CameraClearFlags.SolidColor;
                camera.backgroundColor = MenuStyle.DeepNavy;
                camera.orthographic = true;
                camera.cullingMask = 0; // everything is Screen Space - Overlay UI
                cameraGo.AddComponent<AudioListener>();
                SceneManager.MoveGameObjectToScene(cameraGo, scene);

                var rootGo = new GameObject("MenusRoot");
                var root = rootGo.AddComponent<MenusRoot>();
                var so = new SerializedObject(root);
                so.FindProperty("mainBackground").objectReferenceValue = LoadSprite(MainBackgroundPath);
                so.FindProperty("characterSelectBackground").objectReferenceValue = LoadSprite(SelectBackgroundPath);
                so.FindProperty("music").objectReferenceValue = AssetDatabase.LoadAssetAtPath<AudioClip>(MusicPath);
                so.FindProperty("character").objectReferenceValue = AssetDatabase.LoadAssetAtPath<CharacterData>(CharacterPath);
                so.ApplyModifiedPropertiesWithoutUndo();
                SceneManager.MoveGameObjectToScene(rootGo, scene);

                EditorSceneManager.SaveScene(scene, ScenePath);
            }
            finally
            {
                EditorSceneManager.CloseScene(scene, true);
            }
        }

        private static Sprite LoadSprite(string path) =>
            AssetDatabase.LoadAllAssetsAtPath(path).OfType<Sprite>().FirstOrDefault();

        private static void SetBuildScenes()
        {
            EditorBuildSettings.scenes = new[]
            {
                new EditorBuildSettingsScene(ScenePath, true),
                new EditorBuildSettingsScene(FightScenePath, true),
            };
            AssetDatabase.SaveAssets(); // writes ProjectSettings/EditorBuildSettings.asset
        }
    }
}
