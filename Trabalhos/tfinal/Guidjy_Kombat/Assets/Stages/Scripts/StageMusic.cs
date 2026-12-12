using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Plays one of the stage's battle themes, picked at random, when the fight scene starts, so every new match
/// (including a rematch, which reloads the scene) gets a theme. It keeps looping across rounds. The same theme is
/// not picked twice in a row when there's a choice. While the game is paused (Time.timeScale 0) the music keeps
/// playing, quieter; fighter sounds are paused through AudioListener.pause, which this source ignores.
/// </summary>
[DisallowMultipleComponent]
public class StageMusic : MonoBehaviour
{
    [SerializeField] private List<AudioClip> battleThemes = new();
    [SerializeField, Range(0f, 1f)] private float volume = 0.55f;
    [Tooltip("Volume multiplier while paused.")]
    [SerializeField, Range(0f, 1f)] private float pausedVolume = 0.4f;

    private static AudioClip lastPlayed;
    private AudioSource source;

    public AudioClip Current => source != null ? source.clip : null;

    private void Awake()
    {
        AudioListener.pause = false;
        source = gameObject.AddComponent<AudioSource>();
        source.playOnAwake = false;
        source.loop = true;
        source.spatialBlend = 0f;
        source.ignoreListenerPause = true;
        source.volume = volume;
    }

    private void Start()
    {
        AudioClip clip = Pick();
        if (clip == null) return;
        lastPlayed = clip;
        source.clip = clip;
        source.Play();
    }

    private void Update()
    {
        source.volume = volume * (Time.timeScale == 0f ? pausedVolume : 1f);
    }

    private AudioClip Pick()
    {
        var choices = new List<AudioClip>();
        foreach (AudioClip clip in battleThemes)
        {
            if (clip != null) choices.Add(clip);
        }
        if (choices.Count == 0) return null;
        if (choices.Count > 1) choices.Remove(lastPlayed);
        return choices[Random.Range(0, choices.Count)];
    }
}
