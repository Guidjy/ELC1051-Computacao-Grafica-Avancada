using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Characters.InputHandling
{
    /// <summary>
    /// The player's button remaps, saved in PlayerPrefs as the Input System's binding-override JSON.
    /// Overrides are per binding, and each binding belongs to one control scheme (KeyboardLeft,
    /// KeyboardRight, Gamepad), so a remap applies to everyone who plays on that scheme.
    /// <c>Instantiate</c> doesn't copy runtime overrides, so every per-player copy of the actions asset
    /// gets them through <see cref="ApplyTo"/>; assets passed there are kept up to date after later edits.
    /// </summary>
    public static class BindingSettings
    {
        private const string PrefsKey = "GuidjyKombat.BindingOverrides";

        private static readonly List<InputActionAsset> live = new();

        /// <summary>Raised after the overrides change (a remap or a reset).</summary>
        public static event Action Changed;

        public static string OverridesJson => PlayerPrefs.GetString(PrefsKey, "");

        /// <summary>Loads the saved overrides into <paramref name="asset"/> and keeps it updated from now on.</summary>
        public static void ApplyTo(InputActionAsset asset)
        {
            if (asset == null) return;
            Load(asset);
            live.RemoveAll(a => a == null);
            if (!live.Contains(asset)) live.Add(asset);
        }

        /// <summary>Stops updating an asset (call before destroying a per-player copy).</summary>
        public static void Forget(InputActionAsset asset) => live.Remove(asset);

        /// <summary>Saves <paramref name="edited"/>'s overrides and copies them to every other live asset.</summary>
        public static void Save(InputActionAsset edited)
        {
            PlayerPrefs.SetString(PrefsKey, edited.SaveBindingOverridesAsJson());
            PlayerPrefs.Save();
            live.RemoveAll(a => a == null);
            foreach (InputActionAsset asset in live)
            {
                if (asset != edited) Load(asset);
            }
            Changed?.Invoke();
        }

        private static void Load(InputActionAsset asset)
        {
            asset.RemoveAllBindingOverrides();
            string json = OverridesJson;
            if (!string.IsNullOrEmpty(json)) asset.LoadBindingOverridesFromJson(json);
        }
    }
}
