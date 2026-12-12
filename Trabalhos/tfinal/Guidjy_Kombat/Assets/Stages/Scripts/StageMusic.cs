using System;
using System.Collections.Generic;
using UnityEngine;
using Random = UnityEngine.Random;

/// <summary>
/// Plays one of the stage's battle themes, picked at random, when the fight scene starts, so every new match
/// (including a rematch, which reloads the scene) gets a theme. It keeps looping across rounds. The same theme is
/// not picked twice in a row when there's a choice. While the game is paused (Time.timeScale 0) the music keeps
/// playing, quieter; fighter sounds are paused through AudioListener.pause, which this source ignores.
/// Each theme has its own volume so they all sound equally loud (Setup Audio measures the files and sets them).
/// </summary>
[DisallowMultipleComponent]
public class StageMusic : MonoBehaviour
{
    [Serializable]
    public class Theme
    {
        public AudioClip clip;
        [Tooltip("Per-theme volume that evens out loudness between themes (set by Tools > Guidjy Kombat > Setup Audio).")]
        [Range(0f, 1f)] public float volume = 1f;
    }

    [SerializeField] private List<Theme> themes = new();
    [Tooltip("Overall music volume, multiplied by each theme's own volume.")]
    [SerializeField, Range(0f, 1f)] private float volume = 1f;
    [Tooltip("Volume multiplier while paused.")]
    [SerializeField, Range(0f, 1f)] private float pausedVolume = 0.4f;

    private static AudioClip lastPlayed;
    private AudioSource source;
    private float themeVolume = 1f;

    public AudioClip Current => source != null ? source.clip : null;

    private void Awake()
    {
        AudioListener.pause = false;
        source = gameObject.AddComponent<AudioSource>();
        source.playOnAwake = false;
        source.loop = true;
        source.spatialBlend = 0f;
        source.ignoreListenerPause = true;
    }

    private void Start()
    {
        Theme theme = Pick();
        if (theme == null) return;
        lastPlayed = theme.clip;
        themeVolume = theme.volume;
        source.clip = theme.clip;
        UpdateVolume();
        source.Play();
    }

    private void Update() => UpdateVolume();

    private void UpdateVolume()
    {
        source.volume = volume * themeVolume * (Time.timeScale == 0f ? pausedVolume : 1f);
    }

    private Theme Pick()
    {
        var choices = new List<Theme>();
        foreach (Theme theme in themes)
        {
            if (theme != null && theme.clip != null) choices.Add(theme);
        }
        if (choices.Count == 0) return null;
        if (choices.Count > 1) choices.RemoveAll(t => t.clip == lastPlayed);
        return choices[Random.Range(0, choices.Count)];
    }
}
