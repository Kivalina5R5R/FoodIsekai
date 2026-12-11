using FoodIsekaiZ.Gameplay;
using FoodIsekaiZ.Players;
using Fortal.Arena;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;

namespace FoodIsekaiZ.Display
{
    // The launcher's START button (kit 3.2): shown until the game starts, and again on the result
    // screen. Lunar walks out and speaks first; the floor number cards come up only once START has
    // been pressed (the launcher has taken the players' credit), so a round cannot be played without
    // paying. On the result screen START reloads the scene for the next group and the new round
    // counts that same press, so the group pays once. In the Editor, press START from
    // Tools > Fortal > Arena Remote Tester, or press P (the only way in Simulation mode).
    // It adds itself every time a scene loads (a new round reloads the scene). Console lines start
    // with [ArenaStartButton].
    public sealed class ArenaStartButton : MonoBehaviour
    {
        // The button of the scene loaded now; an older one being destroyed must not remove START.
        private static ArenaStartButton current;

        // Set when START on the result screen reloads the scene; the next scene's button uses it as
        // its own press, because the launcher has already taken the credit for that round.
        private static bool startCarriedIntoNextRound;

        private PlayerReadySelection readySelection;
        private FoodIsekaiZGameManager gameManager;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            current = null;
            startCarriedIntoNextRound = false;
            SceneManager.sceneLoaded -= OnSceneLoaded;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            SceneManager.sceneLoaded += OnSceneLoaded;
            Attach();
        }

        private static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            Attach();
        }

        private static void Attach()
        {
            if (FindFirstObjectByType<ArenaStartButton>() != null) return;

            var selection = FindFirstObjectByType<PlayerReadySelection>(FindObjectsInactive.Include);
            if (selection == null)
            {
                Debug.LogWarning("[ArenaStartButton] No ready phase: the launcher has no START");
                return;
            }

            current = new GameObject("Arena Start Button").AddComponent<ArenaStartButton>();
            current.Connect(selection, FindFirstObjectByType<FoodIsekaiZGameManager>(FindObjectsInactive.Include));
        }

        private void Connect(PlayerReadySelection selection, FoodIsekaiZGameManager manager)
        {
            readySelection = selection;
            gameManager = manager;
            readySelection.WaitForStartPress();
            if (startCarriedIntoNextRound)
            {
                startCarriedIntoNextRound = false;
                readySelection.StartPressed();
                Debug.Log("[ArenaStartButton] START from the result screen counts for this round", this);
            }

            // Simulation mode has no launcher, so only the P key presses START there.
            var uwbManager = FindAnyObjectByType<Fortal.UWB.UWBManager>();
            if (uwbManager != null && uwbManager.IsSimulationMode)
            {
                Debug.Log("[ArenaStartButton] Simulation mode: press P for START", this);
                return;
            }

            FortalArenaButtons.AddStart(Press, CanPress);
            Debug.Log("[ArenaStartButton] The number cards wait for the launcher's START (or P)", this);
        }

        // Before the game starts, or once the result screen is up.
        private bool CanPress()
        {
            return IsWaitingForStart || IsShowingResult;
        }

        private bool IsWaitingForStart => readySelection != null && readySelection.IsWaitingForStart;

        private bool IsShowingResult =>
            gameManager != null && gameManager.UsesMealWaves &&
            gameManager.CurrentMealWavePhase == MealWavePhase.Completed &&
            !gameManager.IsPhasePresentationPaused;

        // The P key does what the launcher's START does.
        private void Update()
        {
            Keyboard keyboard = Keyboard.current;
            if (keyboard == null || !keyboard.pKey.wasPressedThisFrame || !CanPress()) return;
            Debug.Log("[ArenaStartButton] START from the P key", this);
            Press();
        }

        private void Press()
        {
            if (IsWaitingForStart)
            {
                Debug.Log("[ArenaStartButton] START: the number cards come up", this);
                readySelection.StartPressed();
                return;
            }

            if (!IsShowingResult) return;
            Debug.Log("[ArenaStartButton] START on the result screen: a new round for the next group", this);
            startCarriedIntoNextRound = true;
            gameManager.RestartRound();
        }

        private void OnDestroy()
        {
            if (current != this) return;
            current = null;
            FortalArenaButtons.Remove("start");
        }
    }
}
