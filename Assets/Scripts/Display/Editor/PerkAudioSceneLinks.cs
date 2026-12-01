using System;
using System.IO;
using FoodIsekaiZ.Audio;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace FoodIsekaiZ.Display.Editor
{
    // Upgrades missing perk audio references in open scenes without saving unrelated edits.
    // Every cue from PerkReveal on loads Assets/Audio/SFX/<cue>.wav; newly added cues also get their default cooldown.
    [InitializeOnLoad]
    internal static class PerkAudioSceneLinks
    {
        static PerkAudioSceneLinks()
        {
            EditorApplication.delayCall += Repair;
            EditorApplication.playModeStateChanged += state =>
            {
                if (state == PlayModeStateChange.EnteredEditMode) Repair();
            };
        }

        [MenuItem("Food Isekai/Repair Perk Audio Links")]
        private static void Repair()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) return;
            foreach (GameSoundPlayer player in Resources.FindObjectsOfTypeAll<GameSoundPlayer>())
            {
                if (!player.gameObject.scene.IsValid() || EditorSceneManager.IsPreviewScene(player.gameObject.scene)) continue;
                var serialized = new SerializedObject(player);
                SerializedProperty clips = serialized.FindProperty("clips");
                SerializedProperty cooldowns = serialized.FindProperty("cooldowns");
                int count = Enum.GetValues(typeof(GameSoundCue)).Length;
                int previousCount = clips.arraySize;
                if (clips.arraySize < count) clips.arraySize = count;
                int previousCooldowns = cooldowns.arraySize;
                if (cooldowns.arraySize < count) cooldowns.arraySize = count;
                for (int i = (int)GameSoundCue.PerkReveal; i < count; i++)
                {
                    if (i >= previousCount || clips.GetArrayElementAtIndex(i).objectReferenceValue == null)
                        clips.GetArrayElementAtIndex(i).objectReferenceValue = AssetDatabase.LoadAssetAtPath<AudioClip>($"Assets/Audio/SFX/{(GameSoundCue)i}.wav");
                    if (i >= previousCooldowns) cooldowns.GetArrayElementAtIndex(i).floatValue = GetDefaultCooldown((GameSoundCue)i);
                }
                bool repaired = serialized.ApplyModifiedProperties();
                foreach (PerkShopPresentation shop in Resources.FindObjectsOfTypeAll<PerkShopPresentation>())
                {
                    if (shop.gameObject.scene != player.gameObject.scene) continue;
                    var shopData = new SerializedObject(shop);
                    SerializedProperty link = shopData.FindProperty("soundPlayer");
                    if (link.objectReferenceValue != null) continue;
                    link.objectReferenceValue = player;
                    repaired |= shopData.ApplyModifiedProperties();
                }
                foreach (SmallPerkPurchasePresentation presentation in Resources.FindObjectsOfTypeAll<SmallPerkPurchasePresentation>())
                {
                    if (presentation.gameObject.scene != player.gameObject.scene) continue;
                    var purchase = new SerializedObject(presentation);
                    SerializedProperty link = purchase.FindProperty("soundPlayer");
                    if (link.objectReferenceValue != null) continue;
                    link.objectReferenceValue = player;
                    repaired |= purchase.ApplyModifiedProperties();
                }
                Directory.CreateDirectory("Temp");
                File.WriteAllText("Temp/PerkAudioSceneLinks.txt", $"Scene: {player.gameObject.scene.path}\nPrevious clips: {previousCount}\nCurrent clips: {clips.arraySize}\nRepaired: {repaired}\nPlayer active: {player.isActiveAndEnabled}\nListener volume: {AudioListener.volume}\nListener paused: {AudioListener.pause}\n");
                if (repaired)
                    Debug.Log("[PerkAudio] Filled missing perk audio links in the open scene. Unrelated scene edits are preserved; save the scene when ready.", player);
            }
        }

        // Seconds before the same cue may play again. Repeating or per-frame events get longer gaps;
        // the result row gap stays below the 0.14-second row interval so every row is heard.
        private static float GetDefaultCooldown(GameSoundCue cue)
        {
            switch (cue)
            {
                case GameSoundCue.WalletFull: return 2f;
                case GameSoundCue.PickupBlocked: return .5f;
                case GameSoundCue.CustomerHurry: return .3f;
                case GameSoundCue.LastCall:
                case GameSoundCue.MealTimeUp:
                case GameSoundCue.ResultMvp:
                    return 1f;
                case GameSoundCue.ResultRow: return .08f;
                case GameSoundCue.ResultCount: return .09f;
                case GameSoundCue.ResultCoinBonus: return .5f;
                case GameSoundCue.MenuPageIn:
                case GameSoundCue.MenuPageOut:
                case GameSoundCue.AutoDeposit:
                case GameSoundCue.HowToOpen:
                case GameSoundCue.HowToClose:
                case GameSoundCue.CustomerLeave:
                    return .3f;
                case GameSoundCue.OrderComplete: return .2f;
                case GameSoundCue.HowToPage: return .15f;
                case GameSoundCue.CustomerEnter: return .35f;
                case GameSoundCue.LanguageSwitch: return .12f;
                default: return .14f;
            }
        }
    }
}
