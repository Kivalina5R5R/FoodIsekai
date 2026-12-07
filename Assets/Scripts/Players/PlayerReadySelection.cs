using System;
using System.Collections;
using System.Collections.Generic;
using FoodIsekaiZ.Audio;
using FoodIsekaiZ.Display;
using FoodIsekaiZ.Gameplay;
using UnityEngine;
using UnityEngine.Events;

namespace FoodIsekaiZ.Players
{
    // Scene startup coordinator: intro completion opens selection; all ready tags release gameplay.
    [DefaultExecutionOrder(-100)]
    public sealed class PlayerReadySelection : MonoBehaviour
    {
        [SerializeField] private UWBPlayerSpawner playerSpawner;
        [SerializeField] private GameObject readyRoot;
        [SerializeField] private PlayerReadyZone[] zones;
        [SerializeField] private GameObject[] gameplayObjects;
        [SerializeField, Min(0.1f)] private float holdSeconds = 2f;
        [SerializeField] private UnityEvent onAllPlayersReady = new UnityEvent();
        [SerializeField] private ReadyPhaseGuide readyGuide;
        [SerializeField] private GameSoundPlayer soundPlayer;

        [Header("Card Layout")]
        // Cards per row: Player 1-4 fill the top row and Player 5-8 the one under it. Each row is
        // centered on its own, and with one row only it sits at the cards' authored center.
        [SerializeField, Min(1)] private int cardsPerRow = 4;
        // Distance between card centers: x across a row, y between rows (Canvas units).
        [SerializeField] private Vector2 cardSpacing = new Vector2(440f, 470f);

        private PlayerNumberSelection selection;
        private bool selectionRequested;
        private bool completed;
        private bool configurationFailed;
        private bool readyShown;
        private readonly List<UWBPlayerController> roundPlayers = new List<UWBPlayerController>();
        private readonly HashSet<int> observedTags = new HashSet<int>();
        private float rosterChangedAt;
        private PlayerReadyZone[] activeZones;
        private Vector2 zoneCenter;
        private bool rosterLocked;
        // At the arena the game waits for the launcher's START (the players have paid) before it starts.
        private bool waitForStartPress;
        private bool startPressed;
        // Per-card feedback state so step, hold and contest sounds play once per change.
        private readonly bool[] zoneOccupied = new bool[UWBPlayerSpawner.MaximumPlayers];
        private readonly bool[] zoneContested = new bool[UWBPlayerSpawner.MaximumPlayers];
        private readonly int[] zoneHoldStep = new int[UWBPlayerSpawner.MaximumPlayers];
        // Card ticks climb D, E, F#, G, A, B, C#, D and hold ticks F#, A, B: notes of the B minor intro music.
        private static readonly float[] CardAppearPitches = { 1f, 1.122f, 1.26f, 1.335f, 1.498f, 1.682f, 1.888f, 2f };
        private static readonly float[] HoldTickPitches = { 1f, 1.189f, 1.335f };

        public bool IsSelecting => selection != null && !completed;
        public bool IsCompleted => completed;
        // True from the intro's end (BeginSelection) until the game starts.
        public bool HasBegun => selectionRequested && !completed;
        // True while the game has not started and START has not been pressed yet.
        public bool IsWaitingForStart => !completed && !startPressed;

        // True once nothing holds the game back for the launcher: START was pressed, or none is needed.
        public bool HasStartGoAhead => !waitForStartPress || startPressed;

        // From now on the number cards come up, and so the game starts, only once StartPressed has
        // been called.
        public void WaitForStartPress() => waitForStartPress = true;

        // START was pressed: the number cards come up once Lunar reaches them in her line.
        public void StartPressed() => startPressed = true;

        private void Awake()
        {
            SetGameplayVisible(false);
            if (readyRoot != null) readyRoot.SetActive(false);
        }

        private void OnEnable()
        {
            if (playerSpawner != null) playerSpawner.PlayerRemoved += OnPlayerRemoved;
        }

        private void OnDisable()
        {
            if (playerSpawner != null) playerSpawner.PlayerRemoved -= OnPlayerRemoved;
        }

        // The launcher took a name off before the round locked: that player leaves the cards, and a
        // number they had already claimed opens again for the others.
        private void OnPlayerRemoved(int tagId)
        {
            if (rosterLocked || completed) return;
            observedTags.Remove(tagId);
            roundPlayers.RemoveAll(player => player == null || player.TagId == tagId);
            if (selection == null) return;

            if (activeZones != null)
            {
                foreach (PlayerReadyZone zone in activeZones)
                {
                    if (selection.GetOwner(zone.PlayerNumber) == tagId) zone.ResetConfirmation();
                }
            }

            selection.RemoveParticipant(tagId);
            ResizeReadyZones();
        }

        // Connected to the intro's completion event instead of starting the game directly.
        public void BeginSelection()
        {
            if (completed || selectionRequested) return;
            selectionRequested = true;
        }

        private void LateUpdate()
        {
            if (!selectionRequested || completed || configurationFailed) return;
            if (selection == null && !TryInitialize()) return;
            AddNewParticipants();

            if (!readyShown)
            {
                if (readyGuide != null && readyGuide.isActiveAndEnabled && !readyGuide.IsReadyForSelection) return;
                // The number cards come up only once the launcher's START has taken the players' credit.
                if (waitForStartPress && !startPressed) return;
                ShowReady();
            }

            var players = roundPlayers;
            for (int z = 0; z < activeZones.Length; z++)
            {
                PlayerReadyZone zone = activeZones[z];
                if (zone.IsEntering || selection.GetOwner(zone.PlayerNumber).HasValue) continue;
                UWBPlayerController candidate = null;
                int occupants = 0;
                for (int p = 0; p < players.Count; p++)
                {
                    UWBPlayerController player = players[p];
                    if (player == null || selection.HasAssignedNumber(player.TagId) ||
                        !player.IsAvailableForSelection || !zone.Contains(player.transform.position))
                        continue;
                    occupants++;
                    candidate = player;
                }
                bool contested = occupants > 1;
                int? candidateTag = occupants == 1 ? candidate.TagId : (int?)null;
                // A long stalled frame cannot count as an uninterrupted hold at the last sampled position.
                float delta = Mathf.Min(Time.unscaledDeltaTime, 0.1f);
                if (selection.TickNumber(zone.PlayerNumber, candidateTag, delta))
                {
                    candidate.Configure(zone.PlayerNumber, candidate.TagId);
                    soundPlayer?.TryPlay(GameSoundCue.ReadyConfirm, true);
                    ResetZoneSound(z);
                }
                else
                {
                    PlayZoneSounds(z, occupants > 0, contested, selection.GetProgress(zone.PlayerNumber));
                }
                zone.ShowProgress(selection.GetProgress(zone.PlayerNumber),
                    selection.GetOwner(zone.PlayerNumber), contested, occupants > 0);
            }

            if (players.Count == 0 || !selection.IsComplete) return;
            foreach (PlayerReadyZone zone in activeZones)
            {
                if (selection.GetOwner(zone.PlayerNumber).HasValue && !zone.IsConfirmationFinished) return;
            }
            // Once locked, a player hidden because the launcher emptied their slot must not hold the start.
            for (int p = 0; p < players.Count && !rosterLocked; p++)
            {
                if (players[p] == null || !players[p].IsAvailableForSelection) return;
            }
            if (waitForStartPress && !startPressed) return;
            bool guideFinished = readyGuide == null || readyGuide.TryFinish();
            if (!rosterLocked && (guideFinished || readyGuide.HasStartedClosing))
            {
                playerSpawner.LockRoundParticipants(roundPlayers);
                rosterLocked = true;
            }
            if (!guideFinished) return;
            completed = true;
            if (readyRoot != null) readyRoot.SetActive(false);
            for (int p = 0; p < players.Count; p++) if (players[p] != null) players[p].EnterGameplay();
            SetGameplayVisible(true);
            playerSpawner.OpenMidGameJoins();
            PlayerSessionLog.BeginSession(players.Count);
            onAllPlayersReady.Invoke();
        }

        private bool TryInitialize()
        {
            if (playerSpawner == null || !playerSpawner.SelectsPlayerNumberBeforeGameplay ||
                readyRoot == null || zones == null || zones.Length < 1 || zones.Length > UWBPlayerSpawner.MaximumPlayers)
            {
                FailConfiguration("Assign the selection spawner, ready root, and one numbered zone per player, up to eight.");
                return false;
            }
            var players = playerSpawner.SpawnedPlayers;
            if (players.Count == 0) return false;
            roundPlayers.Clear();
            for (int i = 0; i < players.Count; i++)
            {
                if (players[i] != null && (playerSpawner.IsStandaloneSimulationMode || players[i].IsAvailableForSelection))
                    roundPlayers.Add(players[i]);
            }
            var tags = new int[roundPlayers.Count];
            for (int i = 0; i < tags.Length; i++) tags[i] = roundPlayers[i].TagId;
            if (!playerSpawner.IsStandaloneSimulationMode)
            {
                if (!observedTags.SetEquals(tags))
                {
                    observedTags.Clear();
                    observedTags.UnionWith(tags);
                    rosterChangedAt = Time.unscaledTime;
                    return false;
                }
                if (Time.unscaledTime - rosterChangedAt < 2f) return false;
            }
            if (tags.Length == 0) return false;
            if (tags.Length > zones.Length)
            {
                FailConfiguration("More online participants than available ready cards.");
                return false;
            }
            var numbers = new bool[zones.Length];
            for (int i = 0; i < zones.Length; i++)
            {
                if (zones[i] == null || !zones[i].IsConfirmationConfigured || zones[i].PlayerNumber < 1 ||
                    zones[i].PlayerNumber > zones.Length || numbers[zones[i].PlayerNumber - 1])
                {
                    FailConfiguration($"Ready zones must contain each number 1-{zones.Length} exactly once.");
                    return false;
                }
                numbers[zones[i].PlayerNumber - 1] = true;
            }
            try
            {
                selection = new PlayerNumberSelection(tags, tags.Length, holdSeconds);
            }
            catch (ArgumentException error)
            {
                FailConfiguration(error.Message);
                return false;
            }
            Array.Sort(zones, (left, right) => left.PlayerNumber.CompareTo(right.PlayerNumber));
            // The cards are laid out around the middle of their authored positions.
            zoneCenter = Vector2.zero;
            foreach (PlayerReadyZone zone in zones) zoneCenter += ((RectTransform)zone.transform).anchoredPosition;
            zoneCenter /= zones.Length;
            ResizeReadyZones();
            for (int i = 0; i < roundPlayers.Count; i++) roundPlayers[i].ShowSelectionMarker(true);
            return true;
        }

        private void AddNewParticipants()
        {
            if (rosterLocked || (readyGuide != null && readyGuide.HasStartedClosing)) return;
            int previousCount = roundPlayers.Count;
            foreach (UWBPlayerController player in playerSpawner.SpawnedPlayers)
            {
                if (roundPlayers.Count >= zones.Length) break;
                if (player == null || !player.IsAvailableForSelection || roundPlayers.Contains(player)) continue;
                if (!selection.TryAddParticipant(player.TagId)) continue;
                roundPlayers.Add(player);
                player.ShowSelectionMarker(true);
            }
            if (roundPlayers.Count == previousCount) return;
            ResizeReadyZones();
            if (!readyShown) return;
            for (int i = previousCount; i < activeZones.Length; i++)
                activeZones[i].PlayEntrance(i - previousCount);
        }

        private void ResizeReadyZones()
        {
            // Never fewer cards than the highest number already claimed, so a claimed card stays on
            // the wall after someone with a lower number leaves.
            int count = roundPlayers.Count;
            for (int number = zones.Length; number > count; number--)
            {
                if (number <= selection.NumberCount && selection.GetOwner(number).HasValue)
                {
                    count = number;
                    break;
                }
            }
            activeZones = new PlayerReadyZone[count];
            for (int i = 0; i < zones.Length; i++)
            {
                bool included = i < activeZones.Length;
                if (!included) zones[i].gameObject.SetActive(false);
                else if (!selection.GetOwner(zones[i].PlayerNumber).HasValue) zones[i].gameObject.SetActive(true);
                if (!included) continue;
                activeZones[i] = zones[i];
                ((RectTransform)zones[i].transform).anchoredPosition = CardPosition(i, activeZones.Length);
                zones[i].RefreshSelectionBounds();
                ResetZoneSound(i);
                if (readyShown) zones[i].ShowProgress(selection.GetProgress(zones[i].PlayerNumber),
                    selection.GetOwner(zones[i].PlayerNumber), false);
            }
        }

        // Card index in rows of cardsPerRow, each row centered across, the rows centered top to bottom.
        private Vector2 CardPosition(int index, int count)
        {
            int perRow = Mathf.Max(1, cardsPerRow);
            int rowCount = (count + perRow - 1) / perRow;
            int row = index / perRow;
            int inRow = Mathf.Min(perRow, count - row * perRow);
            float x = (index % perRow - (inRow - 1) * .5f) * cardSpacing.x;
            float y = ((rowCount - 1) * .5f - row) * cardSpacing.y;
            return zoneCenter + new Vector2(x, y);
        }

        private void ShowReady()
        {
            readyShown = true;
            readyRoot.SetActive(true);
            for (int i = 0; i < activeZones.Length; i++)
            {
                activeZones[i].PlayEntrance(i);
                activeZones[i].ShowProgress(0f, null, false);
            }
            if (soundPlayer != null) StartCoroutine(PlayCardAppearSounds(activeZones.Length));
        }

        // Matches the cards' staggered entrance, which starts each card 0.09 seconds after the previous one.
        private IEnumerator PlayCardAppearSounds(int count)
        {
            for (int i = 0; i < count; i++)
            {
                if (i > 0) yield return new WaitForSecondsRealtime(0.09f);
                soundPlayer.TryPlay(GameSoundCue.ReadyCardAppear, false, CardAppearPitches[Mathf.Min(i, CardAppearPitches.Length - 1)]);
            }
        }

        private void PlayZoneSounds(int index, bool occupied, bool contested, float progress)
        {
            if (index >= zoneOccupied.Length) return;
            if (occupied != zoneOccupied[index])
                soundPlayer?.TryPlay(occupied ? GameSoundCue.ReadyStepOn : GameSoundCue.ReadyStepOff);
            if (contested && !zoneContested[index]) soundPlayer?.TryPlay(GameSoundCue.ReadyContested);
            // One tick per quarter of the hold, each a step higher toward the confirmation.
            int step = Mathf.FloorToInt(progress * 4f);
            if (step > zoneHoldStep[index] && step > 0)
                soundPlayer?.TryPlay(GameSoundCue.ReadyHoldTick, false,
                    HoldTickPitches[Mathf.Min(step - 1, HoldTickPitches.Length - 1)]);
            zoneOccupied[index] = occupied;
            zoneContested[index] = contested;
            zoneHoldStep[index] = step;
        }

        private void ResetZoneSound(int index)
        {
            if (index >= zoneOccupied.Length) return;
            zoneOccupied[index] = false;
            zoneContested[index] = false;
            zoneHoldStep[index] = 0;
        }

        private void SetGameplayVisible(bool visible)
        {
            if (gameplayObjects == null) return;
            foreach (GameObject target in gameplayObjects)
            {
                if (target != null) target.SetActive(visible);
            }
        }

        private void FailConfiguration(string message)
        {
            configurationFailed = true;
            Debug.LogError($"[PlayerReadySelection] {message}", this);
        }
    }
}
