using FoodIsekaiZ.Display;
using System;
using System.Collections.Generic;
using Fortal.Arena;
using Fortal.UWB;
using UnityEngine;

namespace FoodIsekaiZ.Players
{
    // Spawns the authored player prefab for each UWB tag that connects, so nobody has to remember
    // which tag belongs to which player (the same way Bounty Hunter joins its players).
    // A tag that is heard goes to a free slot, first come first served, up to Max Players:
    //   with the ready phase on, it joins without a number and the player picks one on a card;
    //   with it off, it becomes the lowest free Player number straight away.
    // A tag keeps its player for the session, so a player who drops out comes back as themself.
    // With Only Launcher Players on, the Fortal launcher's list decides who plays, at any time
    // (see MAIN_ARENA_PLAYERS_AND_TAGS.md):
    //   a tag with no customer name never plays, even when it is on the floor;
    //   before the round locks, a player whose name is taken off the list leaves (PlayerRemoved);
    //   once the round is locked each slot follows the list:
    //     a customer moved to a spare hat keeps their slot, score and number under the new tag,
    //     a name taken off empties the slot at once (handled like a lost signal),
    //     a newly listed tag joins mid-game (below).
    // Once gameplay runs (OpenMidGameJoins) a new tag joins straight away as the next Player number,
    // with no ready card and a score of 0. When every number is used, it takes over a slot whose name
    // was taken off (SlotTakenOver clears the old score), or waits for the next round.
    // Standalone Simulation spawns Simulation Player Count players instead; the Inspector's Add Player
    // button adds more while the game runs.
    // Console lines start with [UWBPlayerSpawner].
    public sealed class UWBPlayerSpawner : MonoBehaviour
    {
        // The wall and floor support up to eight players at once.
        public const int MaximumPlayers = 8;

        [Header("Player Template")]
        [Tooltip("Required authored player prefab, including its plate and inventory display.")]
        [SerializeField] private UWBPlayerController playerPrefab;
        [SerializeField] private Transform playerParent;
        [SerializeField] private MealFoodDisplay mealFoodDisplay;
        [SerializeField] private bool spawnOnStart = true;
        [Tooltip("Tags join without a number; the ready phase chooses Player 1-8 before gameplay. Off: each tag becomes the next free Player number.")]
        [SerializeField] private bool selectPlayerNumberBeforeGameplay;

        [Header("Player Size")]
        [Tooltip("ขนาดโดยรวมของ Player ทุกตัว รวมจานและ collider")]
        [SerializeField, Min(0.05f)] private float playerScale = 1f;

        [Header("Players")]
        [Tooltip("จำนวนผู้เล่นสูงสุด Tag ที่ต่อเข้ามาเกินจำนวนนี้จะไม่ได้เล่น ไม่ต้องตั้ง Tag ID เอง Tag ไหนต่อก่อนได้ช่องก่อน")]
        [InspectorName("Max Players")]
        [SerializeField, Range(1, MaximumPlayers)] private int playerCount = MaximumPlayers;
        [Tooltip("ตำแหน่ง X/Z เริ่มต้นของ Player ช่อง 1, 2, ... ก่อน UWB frame แรก และใช้เป็นจุดเกิดใน standalone Simulation (Vector2.y คือ world Z)")]
        [SerializeField] private Vector2[] startPositions =
        {
            new Vector2(-3.3f, -1.65f),
            new Vector2(-1.1f, -1.65f),
            new Vector2(1.1f, -1.65f),
            new Vector2(3.3f, -1.65f),
            new Vector2(-4.4f, -1.65f),
            new Vector2(4.4f, -1.65f),
            new Vector2(-2.2f, -3.3f),
            new Vector2(2.2f, -3.3f)
        };

        [Header("Simulation")]
        [Tooltip("จำนวนผู้เล่นจำลอง 1-8 คน มีผลตอน Spawn / เริ่มเกมใหม่ เฉพาะโหมด Simulation")]
        [SerializeField, Range(1, MaximumPlayers)] private int simulationPlayerCount = 4;

        [Header("Launcher Players")]
        [Tooltip("เปิด: เฉพาะ Tag ที่ลูกค้า login ผ่าน Launcher เท่านั้นที่ได้เล่น Tag อื่นต่อเข้ามาเกมก็ไม่ detect / ปิด: Tag ไหนต่อก่อนได้เล่นก่อน (ไว้เทสโดยไม่มี Launcher)")]
        [SerializeField] private bool onlyLauncherPlayers = true;

        [Header("Serial Presence")]
        [Tooltip("In Serial mode, disable each Player GameObject until its UWB tag is receiving fresh data. The spawner keeps the tag registered so it can be re-enabled.")]
        [SerializeField] private bool disableOfflinePlayersInSerial = true;

        private readonly List<UWBPlayerController> spawnedPlayers = new List<UWBPlayerController>();
        // Tags turned away, logged once each.
        private readonly HashSet<int> refusedTags = new HashSet<int>();
        // Tags kept out because the launcher does not list them, logged once each.
        private readonly HashSet<int> ignoredTags = new HashSet<int>();
        // Listed tags that found no free slot in the locked round, logged once each.
        private readonly HashSet<int> waitingTags = new HashSet<int>();
        // The launcher customer each player belongs to (their Fortal ID, or their name when they have
        // none), so a customer handed a spare hat is found again under the new tag.
        private readonly Dictionary<UWBPlayerController, string> customerKeys = new Dictionary<UWBPlayerController, string>();
        private UWBManager uwbManager;
        private bool standaloneSimulationMode;
        private HashSet<UWBPlayerController> roundPlayers;
        // True while gameplay runs: from the end of the ready phase until the results.
        private bool midGameJoinsOpen;

        public IReadOnlyList<UWBPlayerController> SpawnedPlayers => spawnedPlayers;
        public bool SelectsPlayerNumberBeforeGameplay => selectPlayerNumberBeforeGameplay;

        // คืนค่า true เมื่อ Spawner อยู่ใน standalone Simulation ของ UWBManager
        public bool IsStandaloneSimulationMode => standaloneSimulationMode;

        // Raised with the tag of a player who left before the round locked, just before that player's
        // object is destroyed, so the ready phase can take them off its cards.
        public event Action<int> PlayerRemoved;

        // Raised when a new customer takes over the slot of one who left, so the old score and
        // anything the old player carried can be cleared.
        public event Action<UWBPlayerController> SlotTakenOver;

        public int MaxPlayers => Mathf.Clamp(playerCount, 1, MaximumPlayers);

        // True when the Inspector's Add Player button can add someone right now.
        public bool CanAddSimulatedPlayer => standaloneSimulationMode && playerPrefab != null &&
            (roundPlayers == null ? FreeSlot() > 0 : midGameJoinsOpen && NextRoundNumber() > 0);

        // Gameplay has started: from now on new players join the locked round directly.
        public void OpenMidGameJoins() => midGameJoinsOpen = true;

        // The results are up: nobody joins until the next round.
        public void CloseMidGameJoins() => midGameJoinsOpen = false;

        // True when the player's tag belongs to a name on the launcher's list (always true with Only
        // Launcher Players off or in standalone Simulation). A round slot whose name was taken off is
        // false: it is empty until someone fills it.
        public bool IsListedPlayer(UWBPlayerController player)
        {
            return player != null && IsLauncherPlayer(player.TagId);
        }

        // Fixes the round's starting players. Anyone else stays hidden until mid-game joins open.
        public void LockRoundParticipants(IReadOnlyList<UWBPlayerController> participants)
        {
            roundPlayers = new HashSet<UWBPlayerController>(participants);
            foreach (var player in spawnedPlayers)
                if (player != null && !roundPlayers.Contains(player)) player.gameObject.SetActive(false);
            var tags = new List<int>();
            foreach (var player in participants) tags.Add(player.TagId);
            Debug.Log($"[UWBPlayerSpawner] Roster locked: tags {string.Join(", ", tags)}", this);
        }

        private void Awake()
        {
            UWBManager manager = FindAnyObjectByType<UWBManager>();
            standaloneSimulationMode = manager != null && manager.IsSimulationMode;
            if (!standaloneSimulationMode || manager == null)
            {
                return;
            }

            // Simulation ของ UWBManager ใช้เป็นตัวเลือกโหมดเท่านั้นใน Spawner นี้
            // จึงปิด pipeline จำลองของ UWB เพื่อไม่ให้ตำแหน่ง Player ถูกเขียนทับ
            manager.enabled = false;
        }

        private void Start()
        {
            uwbManager = standaloneSimulationMode ? null : FindAnyObjectByType<UWBManager>();
            if (uwbManager != null) uwbManager.TagDetected += ConnectDetectedTag;
            if (spawnOnStart)
            {
                SpawnPlayers();
            }
        }

        private void OnEnable()
        {
            FortalArenaPlayers.Changed += OnLauncherListChanged;
        }

        private void OnDisable()
        {
            FortalArenaPlayers.Changed -= OnLauncherListChanged;
        }

        private void Update()
        {
            RefreshPlayerPresence();
        }

        // A tag may play only when a customer logged in with it on the launcher page.
        private bool IsLauncherPlayer(int tagId)
        {
            return !FollowsLauncher || FortalArenaPlayers.TryGetByTag(tagId, out _);
        }

        private bool FollowsLauncher => onlyLauncherPlayers && !standaloneSimulationMode;

        // The customer a listed tag belongs to: their Fortal ID, or their name for a guest without
        // one. Empty when the tag is not on the list.
        private static string CustomerKey(int tagId)
        {
            if (!FortalArenaPlayers.TryGetByTag(tagId, out FortalArenaPlayers.Player customer)) return "";
            return string.IsNullOrEmpty(customer.id) ? "name:" + customer.name : "id:" + customer.id;
        }

        private bool IsTagHeld(int tagId) => FindByTag(tagId) != null;

        private UWBPlayerController FindByTag(int tagId)
        {
            foreach (UWBPlayerController player in spawnedPlayers)
                if (player != null && player.TagId == tagId) return player;
            return null;
        }

        // The launcher sends the whole list again on every change. Each player is matched to it:
        // a still-listed tag keeps its player (whoever's name it now carries, so swapped hats swap
        // names), a customer on a new tag moves their slot to that tag, and a name taken off removes
        // the player before the round or empties the slot during it.
        private void OnLauncherListChanged()
        {
            ignoredTags.Clear();
            refusedTags.Clear();
            waitingTags.Clear();
            if (!FollowsLauncher) return;

            for (int i = spawnedPlayers.Count - 1; i >= 0; i--)
            {
                UWBPlayerController player = spawnedPlayers[i];
                if (player == null) continue;
                if (IsLauncherPlayer(player.TagId))
                {
                    customerKeys[player] = CustomerKey(player.TagId);
                    continue;
                }

                if (roundPlayers == null)
                {
                    RemoveUnnumbered(i, "its name is off the launcher's list");
                    continue;
                }

                // Players left out of the locked round stay hidden until their tag is listed and heard.
                if (!roundPlayers.Contains(player)) continue;

                if (TryFindNewTagOfCustomer(player, out int newTag))
                {
                    MoveToTag(player, newTag, "the same customer now wears this tag");
                    continue;
                }

                Debug.Log($"[UWBPlayerSpawner] Player {player.PlayerId} (tag {player.TagId}) is off the launcher's list: the slot is empty", this);
            }
        }

        // A round player whose customer is still listed under a tag nobody holds yet.
        private bool TryFindNewTagOfCustomer(UWBPlayerController player, out int newTag)
        {
            newTag = 0;
            if (!customerKeys.TryGetValue(player, out string key) || key.Length == 0) return false;

            foreach (FortalArenaPlayers.Player customer in FortalArenaPlayers.Players)
            {
                if (IsTagHeld(customer.tag) || CustomerKey(customer.tag) != key) continue;
                newTag = customer.tag;
                return true;
            }

            return false;
        }

        // The player keeps its slot, number and score; only the tag it reads changes.
        private void MoveToTag(UWBPlayerController player, int newTag, string reason)
        {
            int oldTag = player.TagId;
            uwbManager?.UnregisterTag(oldTag);
            if (player.PlayerId > 0) player.Configure(player.PlayerId, newTag);
            else player.SetTagId(newTag);
            uwbManager?.RegisterTag(newTag);
            customerKeys[player] = CustomerKey(newTag);
            Debug.Log($"[UWBPlayerSpawner] Player {player.PlayerId} moves from tag {oldTag} to tag {newTag}: {reason}", this);
        }

        // A player who is not in a locked round simply leaves; their tag, if heard again while listed,
        // joins as a new player.
        private void RemoveUnnumbered(int index, string reason)
        {
            UWBPlayerController player = spawnedPlayers[index];
            int tagId = player.TagId;
            spawnedPlayers.RemoveAt(index);
            customerKeys.Remove(player);
            uwbManager?.UnregisterTag(tagId);
            PlayerRemoved?.Invoke(tagId);
            player.gameObject.SetActive(false);
            Destroy(player.gameObject);
            Debug.Log($"[UWBPlayerSpawner] Tag {tagId} left: {reason}", this);
        }

        // The number after the highest one in the round; past Max Players, the lowest number nobody
        // picked. 0 when every number is used.
        private int NextRoundNumber()
        {
            var used = new HashSet<int>();
            int highest = 0;
            foreach (UWBPlayerController player in roundPlayers)
            {
                if (player == null) continue;
                used.Add(player.PlayerId);
                highest = Mathf.Max(highest, player.PlayerId);
            }

            if (highest < MaxPlayers) return highest + 1;
            for (int number = 1; number <= MaxPlayers; number++)
                if (!used.Contains(number)) return number;
            return 0;
        }

        // A tag heard while gameplay runs joins as the next number. Waiting is the player already
        // spawned for this tag but left out when the round locked, or null for a brand-new tag.
        private void JoinMidGame(int tagId, UWBPlayerController waiting)
        {
            int number = NextRoundNumber();
            if (number == 0)
            {
                // The unnumbered player makes way, so the tag counts as new when it is heard again.
                if (waiting != null) RemoveUnnumbered(spawnedPlayers.IndexOf(waiting), "every number is used");
                else FillEmptySlot(tagId);
                return;
            }

            UWBPlayerController player = waiting != null ? waiting : SpawnLivePlayer(number, tagId);
            EnterRound(player, number);
        }

        // Gives the player their number and plate; their score starts at 0 because the number is new.
        private void EnterRound(UWBPlayerController player, int number)
        {
            player.Configure(number, player.TagId);
            player.EnterGameplay();
            roundPlayers.Add(player);
            player.gameObject.SetActive(true);
            Debug.Log($"[UWBPlayerSpawner] Tag {player.TagId} joined mid-game as Player {number}", this);
        }

        // With every number used, a newly listed tag takes the lowest round slot whose name was taken
        // off, or waits for the next round.
        private void FillEmptySlot(int tagId)
        {
            UWBPlayerController empty = null;
            foreach (UWBPlayerController player in roundPlayers)
            {
                if (player == null || IsLauncherPlayer(player.TagId)) continue;
                if (empty == null || player.PlayerId < empty.PlayerId) empty = player;
            }

            if (empty != null)
            {
                SlotTakenOver?.Invoke(empty);
                MoveToTag(empty, tagId, "it fills an empty slot");
                return;
            }

            if (waitingTags.Add(tagId))
                Debug.Log($"[UWBPlayerSpawner] Tag {tagId} waits for the next round: every slot in this one is held", this);
        }

        // Says once per tag (again after the launcher's list changes) that a heard tag is kept out, with
        // the tags the launcher did list, so a tag number mismatch shows in the log.
        private void LogIgnoredTag(int tagId)
        {
            if (!ignoredTags.Add(tagId)) return;

            var listed = new List<int>();
            foreach (FortalArenaPlayers.Player customer in FortalArenaPlayers.Players) listed.Add(customer.tag);
            Debug.Log($"[UWBPlayerSpawner] Tag {tagId} is heard but kept out: the launcher lists tags " +
                $"{(listed.Count > 0 ? string.Join(", ", listed) : "none")}", this);
        }

        private void OnDestroy()
        {
            if (uwbManager != null) uwbManager.TagDetected -= ConnectDetectedTag;
            if (standaloneSimulationMode || uwbManager == null)
            {
                return;
            }

            for (int i = 0; i < spawnedPlayers.Count; i++)
            {
                if (spawnedPlayers[i] != null)
                {
                    uwbManager.UnregisterTag(spawnedPlayers[i].TagId);
                }
            }
        }

        [ContextMenu("Spawn Players")]
        public void SpawnPlayers()
        {
            if (!Application.isPlaying)
            {
                Debug.LogWarning("[UWBPlayerSpawner] Spawn Players ใช้ใน Play Mode", this);
                return;
            }

            if (playerPrefab == null)
            {
                Debug.LogError("[UWBPlayerSpawner] Assign the authored player prefab before spawning.", this);
                return;
            }

            ClearSpawnedPlayers();
            roundPlayers = null;
            midGameJoinsOpen = false;

            // Live UWB spawns nobody up front: every tag that connects joins by itself.
            if (!standaloneSimulationMode)
            {
                Debug.Log($"[UWBPlayerSpawner] Waiting for UWB tags: the first {MaxPlayers} to connect join, no tag IDs to set", this);
                return;
            }

            int count = Mathf.Clamp(simulationPlayerCount, 1, MaximumPlayers);
            for (int slot = 1; slot <= count; slot++) SpawnSimulatedPlayer(slot);
        }

        // Adds one simulated player: before the round locks they pick a number on the ready cards like
        // everyone else; during gameplay they join straight away as the next Player number.
        public void AddSimulatedPlayer()
        {
            if (!CanAddSimulatedPlayer) return;

            if (roundPlayers == null)
            {
                SpawnSimulatedPlayer(FreeSlot());
                return;
            }

            int number = NextRoundNumber();
            EnterRound(SpawnSimulatedPlayer(number), number);
        }

        // Simulated players have no real tag; their spawn order stands in as the tag ID.
        private UWBPlayerController SpawnSimulatedPlayer(int slot)
        {
            UWBPlayerController controller = CreatePlayer(playerParent != null ? playerParent : transform);
            controller.SetUwbTrackingEnabled(false);
            AssignIdentity(controller, slot, spawnedPlayers.Count + 1);
            controller.SetStandaloneWorldPosition(StartPosition(slot));
            controller.SetPlayerScale(playerScale);
            controller.gameObject.SetActive(true);
            spawnedPlayers.Add(controller);
            return controller;
        }

        public bool TryGetPlayer(int playerId, out UWBPlayerController player)
        {
            for (int i = 0; i < spawnedPlayers.Count; i++)
            {
                if (spawnedPlayers[i] != null && spawnedPlayers[i].PlayerId == playerId)
                {
                    player = spawnedPlayers[i];
                    return true;
                }
            }

            player = null;
            return false;
        }

        // Start positions are listed per slot, starting at slot 1.
        private Vector2 StartPosition(int slot)
        {
            int index = slot - 1;
            return startPositions != null && index >= 0 && index < startPositions.Length ? startPositions[index] : Vector2.zero;
        }

        // With the ready phase the slot only picks the start position; without it the slot is the Player number.
        private void AssignIdentity(UWBPlayerController controller, int slot, int tagId)
        {
            if (selectPlayerNumberBeforeGameplay)
            {
                controller.ConfigureUnassignedTag(tagId);
                return;
            }

            controller.Configure(slot, tagId);
        }

        private UWBPlayerController CreatePlayer(Transform targetParent)
        {
            UWBPlayerController instance = Instantiate(playerPrefab, targetParent);
            instance.GetComponentInChildren<PlayerPlateDisplay>(true)?.BindMealDisplay(mealFoodDisplay);
            instance.gameObject.SetActive(false);
            return instance;
        }

        private void ClearSpawnedPlayers()
        {
            for (int i = 0; i < spawnedPlayers.Count; i++)
            {
                if (spawnedPlayers[i] != null)
                {
                    if (uwbManager != null)
                    {
                        uwbManager.UnregisterTag(spawnedPlayers[i].TagId);
                    }

                    spawnedPlayers[i].gameObject.SetActive(false);
                    Destroy(spawnedPlayers[i].gameObject);
                }
            }

            spawnedPlayers.Clear();
            customerKeys.Clear();
            refusedTags.Clear();
            waitingTags.Clear();
        }

        // A tag was heard. A new one takes the next free slot; with none left it is turned away.
        private void ConnectDetectedTag(int tagId)
        {
            if (standaloneSimulationMode || playerPrefab == null || tagId < 0 || refusedTags.Contains(tagId)) return;
            UWBPlayerController holder = FindByTag(tagId);
            bool leftOutOfRound = holder != null && roundPlayers != null && !roundPlayers.Contains(holder);
            if (holder != null && !leftOutOfRound) return;

            // Not refused for good: the tag is heard every frame, so it joins once the launcher lists it.
            if (!IsLauncherPlayer(tagId))
            {
                LogIgnoredTag(tagId);
                return;
            }

            if (roundPlayers != null)
            {
                // Between the lock and gameplay, and on the results, the tag is simply heard again later.
                if (midGameJoinsOpen) JoinMidGame(tagId, holder);
                return;
            }

            int slot = FreeSlot();
            if (slot == 0)
            {
                RefuseTag(tagId, $"all {MaxPlayers} players already have a tag");
                return;
            }

            SpawnLivePlayer(slot, tagId);
            Debug.Log(selectPlayerNumberBeforeGameplay
                ? $"[UWBPlayerSpawner] Tag {tagId} joined; it picks a Player number on the ready cards"
                : $"[UWBPlayerSpawner] Tag {tagId} joined as Player {slot}", this);
        }

        private UWBPlayerController SpawnLivePlayer(int slot, int tagId)
        {
            UWBPlayerController controller = CreatePlayer(playerParent != null ? playerParent : transform);
            controller.SetUwbTrackingEnabled(true);
            AssignIdentity(controller, slot, tagId);
            Vector2 start = StartPosition(slot);
            controller.transform.localPosition = new Vector3(start.x, 0.12f, start.y);
            controller.SetPlayerScale(playerScale);
            uwbManager.RegisterTag(tagId);
            spawnedPlayers.Add(controller);
            customerKeys[controller] = CustomerKey(tagId);
            controller.gameObject.SetActive(true);
            return controller;
        }

        // The lowest slot (1 to Max Players) nobody holds yet, or 0 when all are taken. Unnumbered
        // ready-phase players hold slots by count, so their next slot is simply the next index.
        private int FreeSlot()
        {
            if (spawnedPlayers.Count >= MaxPlayers) return 0;
            if (selectPlayerNumberBeforeGameplay) return spawnedPlayers.Count + 1;

            for (int slot = 1; slot <= MaxPlayers; slot++)
            {
                if (!TryGetPlayer(slot, out _)) return slot;
            }

            return 0;
        }

        private void RefuseTag(int tagId, string reason)
        {
            refusedTags.Add(tagId);
            Debug.Log($"[UWBPlayerSpawner] Tag {tagId} turned away: {reason}", this);
        }

        // A player shows only while they are in the round (once it is locked), their tag is on the
        // launcher's list, and, in Serial mode, their tag is heard. An emptied slot therefore behaves
        // like a lost signal: the player object hides and nothing waits for it.
        private void RefreshPlayerPresence()
        {
            if (standaloneSimulationMode)
            {
                return;
            }

            if (uwbManager == null)
            {
                uwbManager = FindAnyObjectByType<UWBManager>();
                if (uwbManager != null) uwbManager.TagDetected += ConnectDetectedTag;
            }

            bool hideOffline = uwbManager != null && disableOfflinePlayersInSerial && uwbManager.IsSerialMode;
            for (int i = 0; i < spawnedPlayers.Count; i++)
            {
                UWBPlayerController player = spawnedPlayers[i];
                if (player == null)
                {
                    continue;
                }

                bool show = (roundPlayers == null || roundPlayers.Contains(player)) &&
                    IsLauncherPlayer(player.TagId) &&
                    (!hideOffline || uwbManager.IsTagOnline(player.TagId));
                if (player.gameObject.activeSelf != show)
                {
                    player.gameObject.SetActive(show);
                }
            }
        }
    }
}
