using FoodIsekaiZ.Gameplay;
using FoodIsekaiZ.Localization;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace FoodIsekaiZ.Display
{
    // The staff menu on the 1920x1080 startup screen (Display 3 in the Editor), worked with the mouse:
    // restart the round, add team coins, end a break early and switch the language. The panel itself
    // is authored in the scene (Food Isekai > Create Admin Menu builds it); this only wires the
    // buttons, routes the canvas to the admin display and writes the live status line.
    public sealed class AdminMenu : MonoBehaviour
    {
        [SerializeField] private FoodIsekaiZGameManager gameManager;
        [SerializeField] private DisplayManager displayManager;
        [SerializeField] private Canvas canvas;
        [SerializeField] private TMP_Text statusText;
        [SerializeField] private Button restartButton;
        [SerializeField] private Button addSmallCoinsButton;
        [SerializeField] private Button addLargeCoinsButton;
        [SerializeField] private Button skipBreakButton;
        [SerializeField] private Button languageButton;
        [SerializeField, Min(1)] private int smallCoinAmount = 100;
        [SerializeField, Min(1)] private int largeCoinAmount = 500;
        // Restart asks for a second click within this time, so one stray click never ends a round.
        [SerializeField, Min(0.5f)] private float restartConfirmSeconds = 3f;

        private float restartArmedUntil = float.NegativeInfinity;
        private string lastAction = "";
        private float nextStatusAt;

        private void Awake()
        {
            if (gameManager == null || canvas == null)
            {
                Debug.LogError("[AdminMenu] Assign the game manager and the admin canvas.", this);
                enabled = false;
                return;
            }
            Listen(restartButton, OnRestart);
            Listen(addSmallCoinsButton, () => AddCoins(smallCoinAmount));
            Listen(addLargeCoinsButton, () => AddCoins(largeCoinAmount));
            Listen(skipBreakButton, OnSkipBreak);
            Listen(languageButton, OnLanguage);
            RouteCanvas();
        }

        private static void Listen(Button button, UnityEngine.Events.UnityAction action)
        {
            if (button != null) button.onClick.AddListener(action);
        }

        // The admin display is decided once the build has found its monitors, so it is followed here.
        private void LateUpdate()
        {
            RouteCanvas();
            if (Time.unscaledTime < nextStatusAt) return;
            nextStatusAt = Time.unscaledTime + 0.25f;
            WriteStatus();
        }

        private void RouteCanvas()
        {
            int display = displayManager != null ? displayManager.AdminDisplayIndex : DisplayOutput.RetiredKioskDisplayIndex;
            if (canvas.targetDisplay != display) canvas.targetDisplay = display;
        }

        private void OnRestart()
        {
            if (Time.unscaledTime > restartArmedUntil)
            {
                restartArmedUntil = Time.unscaledTime + restartConfirmSeconds;
                Report("Click RESTART again to confirm");
                return;
            }
            Debug.Log("[AdminMenu] Restart", this);
            gameManager.RestartRound();
        }

        private void AddCoins(int amount)
        {
            gameManager.AwardTeamCoins(amount);
            Report($"+{amount} coins");
        }

        private void OnSkipBreak()
        {
            if (gameManager.CurrentMealWavePhase != MealWavePhase.Intermission)
            {
                Report("Skip break works only during a break");
                return;
            }
            gameManager.EndIntermissionEarly();
            Report("Break ended");
        }

        private void OnLanguage()
        {
            GameLanguage.Toggle();
            Report($"Language: {GameLanguage.Current}");
        }

        private void Report(string action)
        {
            lastAction = action;
            Debug.Log($"[AdminMenu] {action}", this);
            WriteStatus();
        }

        private void WriteStatus()
        {
            if (statusText == null) return;
            string meal = gameManager.UsesMealWaves
                ? $"Meal {gameManager.CurrentWaveNumber}/{gameManager.TotalWaveCount}  ·  {gameManager.CurrentMealWavePhase}  ·  " +
                  $"{Mathf.CeilToInt(gameManager.MealPhaseRemainingSeconds)}s"
                : "Free play";
            if (gameManager.IsWaitingForStartup) meal = "Waiting for start";
            statusText.text = $"{meal}\nCoins {gameManager.TotalBankedMoney}  ·  Score {gameManager.TeamScore}  ·  " +
                $"Served {gameManager.ServedOrderCount}  ·  Missed {gameManager.ExpiredOrderCount}\n{lastAction}";
        }
    }
}
