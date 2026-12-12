using System.Collections.Generic;
using System.IO;
using System.Linq;
using Characters.Audio;
using Characters.Combat;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Characters.EditorTools
{
    /// <summary>
    /// Tools > Guidjy Kombat > Setup Audio:
    ///   - import settings: Aoko's voice lines and SFX decompress on load (short, played often); the battle themes
    ///     stream as Vorbis,
    ///   - builds Aoko/Data/AokoSounds.asset from the clip file names (see <see cref="MoveVoices"/>) and sets it on
    ///     AokoData.asset,
    ///   - adds a StageMusic object with every battle theme to the Tohno Mansion scene.
    /// Safe to run again: it rebuilds the sound asset and updates the existing StageMusic.
    /// </summary>
    public static class AudioSetup
    {
        private const string AokoAudio = "Assets/Characters/Aoko/Assets/Audio";
        private const string Voices = AokoAudio + "/VoiceLines";
        private const string Effects = AokoAudio + "/SoundEffects";
        private const string SoundsPath = "Assets/Characters/Aoko/Data/AokoSounds.asset";
        private const string CharacterPath = "Assets/Characters/Aoko/Data/AokoData.asset";
        private const string MusicFolder = "Assets/Stages/Assets/Music";
        private const string FightScenePath = "Assets/Stages/TohnoMansion/TohnoMansion.unity";

        /// <summary>(voice clip, projectile clip or null, move display names).</summary>
        private static readonly (string voice, string projectile, string[] moves)[] MoveVoices =
        {
            ("StandingLight", null, new[] { "5A", "j.A" }),
            ("StandingMedium", null, new[] { "5B", "j.B" }),
            ("StandingHeavy", null, new[] { "5C", "4C", "j.C" }),
            ("CrouchingLight", null, new[] { "2A" }),
            ("CrouchingMedium", null, new[] { "2B" }),
            ("CrouchingHeavy", null, new[] { "2C" }),
            ("Laucher", null, new[] { "3C" }),
            ("236Special", "236SpecialProjectile", new[] { "236A", "236B", "236C" }),
            ("214Special", "214SpecialProjectile", new[] { "214A", "214B", "214C", "j.214A", "j.214B", "j.214C" }),
            ("22Special", "22SpecialProjectile", new[] { "22A", "22B", "22C" }),
            ("421Special", "421SpecialProjectile", new[] { "421A", "421B", "421C" }),
            ("623Special", null, new[] { "623A", "623B", "623C", "j.623A", "j.623B", "j.623C" }),
            ("63214Special", null, new[] { "63214A", "63214B", "63214C" }),
            ("41236CArcDrive", "ArcDriveBeam", new[] { "41236C", "41236C (whiff)" }),
        };

        [MenuItem("Tools/Guidjy Kombat/Setup Audio")]
        public static void Setup()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Debug.LogError("Setup Audio: exit Play mode first.");
                return;
            }
            ImportSettings();
            BuildAokoSounds();
            SetupStageMusic();
        }

        // ---------------------------------------------------------------- import settings

        private static void ImportSettings()
        {
            foreach (string path in Clips(AokoAudio))
            {
                SetLoadType(path, AudioClipLoadType.DecompressOnLoad, AudioCompressionFormat.PCM);
            }
            foreach (string path in Clips(MusicFolder))
            {
                SetLoadType(path, AudioClipLoadType.Streaming, AudioCompressionFormat.Vorbis, 0.7f);
            }
        }

        private static void SetLoadType(string path, AudioClipLoadType loadType, AudioCompressionFormat format,
            float quality = 1f)
        {
            if (AssetImporter.GetAtPath(path) is not AudioImporter importer) return;
            AudioImporterSampleSettings settings = importer.defaultSampleSettings;
            if (settings.loadType == loadType && settings.compressionFormat == format) return;
            settings.loadType = loadType;
            settings.compressionFormat = format;
            settings.quality = quality;
            settings.preloadAudioData = true;
            importer.defaultSampleSettings = settings;
            importer.SaveAndReimport();
        }

        private static IEnumerable<string> Clips(string folder) =>
            AssetDatabase.FindAssets("t:AudioClip", new[] { folder })
                .Select(AssetDatabase.GUIDToAssetPath)
                .OrderBy(p => p, System.StringComparer.Ordinal);

        // ---------------------------------------------------------------- Aoko

        private static void BuildAokoSounds()
        {
            var sounds = AssetDatabase.LoadAssetAtPath<CharacterSounds>(SoundsPath);
            if (sounds == null)
            {
                sounds = ScriptableObject.CreateInstance<CharacterSounds>();
                AssetDatabase.CreateAsset(sounds, SoundsPath);
            }

            var character = AssetDatabase.LoadAssetAtPath<CharacterData>(CharacterPath);
            var knownMoves = new HashSet<string>(character != null
                ? character.moves.Where(m => m != null).Select(m => m.displayName)
                : Enumerable.Empty<string>());
            // Versions reached by branching (whiff) aren't in the move list but are still moves.
            foreach (MoveData m in character != null ? character.moves : new List<MoveData>())
            {
                if (m != null && m.branchIfNoHit != null) knownMoves.Add(m.branchIfNoHit.displayName);
            }

            sounds.moves = new List<MoveSound>();
            foreach ((string voice, string projectile, string[] moves) in MoveVoices)
            {
                foreach (string name in moves)
                {
                    if (knownMoves.Count > 0 && !knownMoves.Contains(name))
                    {
                        Debug.LogWarning($"Setup Audio: Aoko has no move '{name}'.");
                    }
                }
                sounds.moves.Add(new MoveSound
                {
                    moves = moves.ToList(),
                    voice = Clip(Voices, voice),
                    projectile = projectile != null ? Clip(Effects, projectile) : null,
                });
            }

            sounds.lightHit = Clip(Effects, "LightHit");
            sounds.mediumHit = Clip(Effects, "MediumHit");
            sounds.heavyHit = Clip(Effects, "HeavyHit");
            sounds.guardHit = Clip(Effects, "GuardHit");
            sounds.throwHit = Clip(Effects, "Grab");
            sounds.throwSuccessVoice = Clip(Voices, "GrabSuccess");
            sounds.throwWhiffVoice = Clip(Voices, "GrabMiss");
            EditorUtility.SetDirty(sounds);

            if (character != null)
            {
                character.sounds = sounds;
                EditorUtility.SetDirty(character);
            }
            else
            {
                Debug.LogError($"Setup Audio: {CharacterPath} not found.");
            }
            AssetDatabase.SaveAssets();
            Debug.Log($"Setup Audio: {SoundsPath} ({sounds.moves.Count} move entries).");
        }

        private static AudioClip Clip(string folder, string name)
        {
            string path = $"{folder}/{name}.wav";
            var clip = AssetDatabase.LoadAssetAtPath<AudioClip>(path);
            if (clip == null) Debug.LogWarning($"Setup Audio: {path} not found.");
            return clip;
        }

        // ---------------------------------------------------------------- stage music

        private static void SetupStageMusic()
        {
            List<string> paths = Clips(MusicFolder).ToList();
            List<AudioClip> themes = paths.Select(AssetDatabase.LoadAssetAtPath<AudioClip>).ToList();
            // Even out loudness: the quietest theme plays at full volume, louder ones are turned down to match.
            // (The themes already peak near 0 dBFS, so the quiet ones can't be boosted without clipping.)
            List<float?> loudness = paths.Select(MeasureLoudnessDb).ToList();
            float quietest = loudness.Where(l => l.HasValue).Select(l => l.Value).DefaultIfEmpty(0f).Min();

            Scene scene = SceneManager.GetSceneByPath(FightScenePath);
            bool openedHere = !scene.isLoaded;
            if (openedHere) scene = EditorSceneManager.OpenScene(FightScenePath, OpenSceneMode.Additive);
            bool wasDirty = scene.isDirty;

            StageMusic music = scene.GetRootGameObjects()
                .Select(go => go.GetComponentInChildren<StageMusic>(true)).FirstOrDefault(m => m != null);
            if (music == null)
            {
                var go = new GameObject("StageMusic");
                SceneManager.MoveGameObjectToScene(go, scene);
                music = go.AddComponent<StageMusic>();
            }

            var so = new SerializedObject(music);
            SerializedProperty list = so.FindProperty("themes");
            list.arraySize = themes.Count;
            var report = new List<string>();
            for (int i = 0; i < themes.Count; i++)
            {
                float gain = loudness[i].HasValue ? Mathf.Pow(10f, (quietest - loudness[i].Value) / 20f) : 1f;
                SerializedProperty element = list.GetArrayElementAtIndex(i);
                element.FindPropertyRelative("clip").objectReferenceValue = themes[i];
                element.FindPropertyRelative("volume").floatValue = Mathf.Clamp01(gain);
                report.Add($"{Path.GetFileNameWithoutExtension(paths[i])} " +
                           (loudness[i].HasValue ? $"{loudness[i].Value:F1} dBFS -> volume {gain:F2}" : "(not measured)"));
            }
            so.FindProperty("volume").floatValue = 1f;
            so.ApplyModifiedPropertiesWithoutUndo();
            Debug.Log("Setup Audio: theme loudness: " + string.Join(", ", report));
            EditorSceneManager.MarkSceneDirty(scene);

            // Save unless the scene already had unsaved edits of the user's (then leave saving to them).
            if (!wasDirty) EditorSceneManager.SaveScene(scene);
            else Debug.LogWarning($"Setup Audio: {Path.GetFileName(FightScenePath)} had unsaved changes; save it to keep the music.");
            if (openedHere) EditorSceneManager.CloseScene(scene, true);

            Debug.Log($"Setup Audio: StageMusic with {themes.Count} battle themes.");
        }

        /// <summary>
        /// Loudness of a 16-bit PCM WAV in dBFS: the mean RMS of its loudest 30% of 0.4 s windows, so quiet intros
        /// and breaks don't count. Null for files it can't read (other formats).
        /// </summary>
        private static float? MeasureLoudnessDb(string assetPath)
        {
            try
            {
                using var reader = new BinaryReader(File.OpenRead(assetPath));
                if (new string(reader.ReadChars(4)) != "RIFF") return null;
                reader.ReadInt32();
                if (new string(reader.ReadChars(4)) != "WAVE") return null;

                int channels = 0, rate = 0, bits = 0, format = 0;
                while (reader.BaseStream.Position + 8 <= reader.BaseStream.Length)
                {
                    string id = new string(reader.ReadChars(4));
                    int size = reader.ReadInt32();
                    long next = reader.BaseStream.Position + size + (size & 1);
                    if (id == "fmt ")
                    {
                        format = reader.ReadInt16();
                        channels = reader.ReadInt16();
                        rate = reader.ReadInt32();
                        reader.ReadInt32();
                        reader.ReadInt16();
                        bits = reader.ReadInt16();
                    }
                    else if (id == "data")
                    {
                        if (format != 1 || bits != 16 || channels <= 0 || rate <= 0) return null;
                        byte[] data = reader.ReadBytes(size);
                        int samples = data.Length / 2;
                        int window = (int)(rate * 0.4f) * channels;
                        const int stride = 8;   // every 8th sample is plenty for an average
                        var rms = new List<double>();
                        for (int start = 0; start + window <= samples; start += window)
                        {
                            double sum = 0;
                            int n = 0;
                            for (int s = start; s < start + window; s += stride)
                            {
                                double v = (short)(data[2 * s] | (data[2 * s + 1] << 8)) / 32768.0;
                                sum += v * v;
                                n++;
                            }
                            rms.Add(System.Math.Sqrt(sum / n));
                        }
                        if (rms.Count == 0) return null;
                        rms.Sort();
                        List<double> loudest = rms.Skip((int)(rms.Count * 0.7)).ToList();
                        double mean = loudest.Average();
                        return mean > 0 ? (float)(20 * System.Math.Log10(mean)) : null;
                    }
                    reader.BaseStream.Position = next;
                }
            }
            catch (IOException e)
            {
                Debug.LogWarning($"Setup Audio: couldn't measure {assetPath}: {e.Message}");
            }
            return null;
        }
    }
}
