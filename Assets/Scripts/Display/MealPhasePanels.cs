using System;
using System.Collections;
using System.Collections.Generic;
using FoodIsekaiZ.Gameplay;
using FoodIsekaiZ.Players;
using TMPro;
using UnityEngine;

namespace FoodIsekaiZ.Display
{
    // Updates live text and visibility on the authored intermission and final report panels.
    public sealed class MealPhasePanels : MonoBehaviour
    {
        [SerializeField] private FoodIsekaiZGameManager gameManager;
        [SerializeField] private GameObject breakPanel;
        [SerializeField] private GameObject[] hideDuringBreak;
        [SerializeField, Min(0.01f)] private float breakSlideDuration = 0.45f;
        [SerializeField, Min(0f)] private float breakSlideDistance = 3f;
        [SerializeField] private GameObject resultsPanel;
        [SerializeField] private UWBPlayerSpawner playerSpawner;
        [SerializeField] private TopHudVisibility topHudVisibility;
        [SerializeField] private MealMenuTransition menuTransition;
        private TMP_Text resultScoreText;
        private TMP_Text resultBonusText;
        private ResultRevealSequence resultReveal;
        private bool resultRevealStarted;
        private readonly List<int> rowScores = new List<int>();
        private readonly TMP_Text[] resultNames = new TMP_Text[UWBPlayerSpawner.MaximumPlayers];
        private readonly TMP_Text[] resultScores = new TMP_Text[UWBPlayerSpawner.MaximumPlayers];
        private readonly GameObject[] resultRows = new GameObject[UWBPlayerSpawner.MaximumPlayers];
        private ResultRowLayout resultLayout;
        private readonly List<int> rankedPlayerIds = new List<int>();
        // The names and row count the result names were last sized for, so they are sized again only on a change.
        private string fittedResultNames;

        private readonly Dictionary<GameObject, bool> previousVisibility = new Dictionary<GameObject, bool>();
        private readonly Dictionary<Transform, Vector3> floorSlideOrigins = new Dictionary<Transform, Vector3>();
        private GameObject exclusivePanel;
        private GameObject requestedPanel;
        private Coroutine transition;
        // The floor tables put away early, as soon as the last customer of a finished meal leaves their slot.
        private Coroutine earlyFloorSlide;
        private bool earlySliding;
        private bool floorSlidOut;
        private Coroutine pendingCover;
        private Action coveredPhaseChange;
        private MealWavePhase previousPhase = MealWavePhase.NotStarted;
        private int previousWave = -1;

        private void Awake()
        {
            // Resolve an already-authored Result instance, including scenes opened before references were wired.
            Transform result = transform.Find("Result");
            if (result != null) resultsPanel = result.gameObject;
            if (playerSpawner == null) playerSpawner = FindAnyObjectByType<UWBPlayerSpawner>();
            breakPanel?.SetActive(false);
            resultsPanel?.SetActive(false);
            if (resultsPanel == null) return;

            Transform resultContent = resultsPanel.transform.Find("Content") ?? resultsPanel.transform;
            resultScoreText = resultContent.Find("TotalScore/Text_Score")?.GetComponent<TMP_Text>();
            resultBonusText = resultContent.Find("TotalScore/Text_Bonus")?.GetComponent<TMP_Text>();
            resultReveal = resultContent.GetComponent<ResultRevealSequence>();
            resultLayout = resultContent.GetComponent<ResultRowLayout>();
            for (int i = 0; i < resultRows.Length; i++)
            {
                Transform row = resultContent.Find($"Player{i + 1}");
                if (row == null) continue;
                resultRows[i] = row.gameObject;
                resultNames[i] = row.Find($"Playr{i + 1}")?.GetComponent<TMP_Text>();
                resultScores[i] = row.Find($"Playr{i + 1}_Score")?.GetComponent<TMP_Text>();
            }
        }

        private void LateUpdate()
        {
            if (exclusivePanel != null) HideOtherUi(exclusivePanel);
            // The customer and serving tables leave the floor as soon as the last customer of the
            // finished meal steps away from their slot, without waiting for them to walk off the wall,
            // or when the meal is skipped straight to its minigames.
            bool floorFree = gameManager != null && (gameManager.AreCustomerSlotsVacated ||
                gameManager.CurrentMealWavePhase == MealWavePhase.Minigame);
            if (!floorSlidOut && !earlySliding && floorFree)
            {
                earlySliding = true;
                earlyFloorSlide = StartCoroutine(SlideFloorOutEarly());
            }
        }

        private IEnumerator SlideFloorOutEarly()
        {
            yield return SlideFloorOut();
            earlySliding = false;
            earlyFloorSlide = null;
        }

        private void HideOtherUi(GameObject panel)
        {
            // Restore each floor object's prior visibility when leaving the break or the final results.
            if ((panel == breakPanel || panel == resultsPanel) && hideDuringBreak != null)
            {
                foreach (GameObject target in hideDuringBreak)
                {
                    if (target == null) continue;
                    if (!previousVisibility.ContainsKey(target))
                        previousVisibility.Add(target, target.activeSelf);
                    if (target.activeSelf) target.SetActive(false);
                }
            }

            Canvas canvas = panel.GetComponentInParent<Canvas>();
            if (canvas == null) return;
            Transform background = canvas.transform.Find("Background");

            // Keep the panel's ancestor chain running, including this event listener.
            Transform branch = panel.transform;
            while (branch != canvas.transform && branch.parent != null)
            {
                Transform parent = branch.parent;
                for (int i = 0; i < parent.childCount; i++)
                {
                    GameObject sibling = parent.GetChild(i).gameObject;
                    if (sibling == branch.gameObject) continue;
                    // Preserve the wall background's authored visibility during either report.
                    if (sibling.transform == background) continue;
                    if (topHudVisibility != null && topHudVisibility.Owns(sibling)) continue;
                    if (!previousVisibility.ContainsKey(sibling))
                        previousVisibility.Add(sibling, sibling.activeSelf);
                    if (sibling.activeSelf) sibling.SetActive(false);
                }
                branch = parent;
            }
        }

        private void RestoreOtherUi()
        {
            // Restore the authored positions before enabling the floor groups again.
            foreach (KeyValuePair<Transform, Vector3> entry in floorSlideOrigins)
                if (entry.Key != null) entry.Key.position = entry.Value;
            floorSlideOrigins.Clear();
            foreach (KeyValuePair<GameObject, bool> entry in previousVisibility)
            {
                if (entry.Key != null) entry.Key.SetActive(entry.Value);
            }
            previousVisibility.Clear();
            floorSlidOut = false;
        }

        private IEnumerator SlideFloorOut()
        {
            // Already put away (or going) since the last customer left: the break only waits for it.
            if (floorSlidOut)
            {
                while (earlySliding) yield return null;
                yield break;
            }
            floorSlidOut = true;
            if (hideDuringBreak == null) yield break;
            foreach (GameObject target in hideDuringBreak)
            {
                if (target == null || !target.activeInHierarchy ||
                    (target.name != "CustomerSlots" && target.name != "FoodStationSlots" &&
                     target.name != "BackgroundT1" && target.name != "BackgroundT2")) continue;
                if (!previousVisibility.ContainsKey(target))
                    previousVisibility.Add(target, target.activeSelf);
                if (!floorSlideOrigins.ContainsKey(target.transform))
                    floorSlideOrigins.Add(target.transform, target.transform.position);
            }
            if (floorSlideOrigins.Count == 0) yield break;

            float elapsed = 0f;
            float duration = Mathf.Max(0.01f, breakSlideDuration);
            while (elapsed < duration)
            {
                elapsed = Mathf.Min(duration, elapsed + Time.unscaledDeltaTime);
                float progress = elapsed / duration;
                float eased = progress * progress * (3f - 2f * progress);
                foreach (KeyValuePair<Transform, Vector3> entry in floorSlideOrigins)
                {
                    if (entry.Key == null) continue;
                    float direction = entry.Key.name == "CustomerSlots" || entry.Key.name == "BackgroundT2"
                        ? 1f : -1f;
                    entry.Key.position = entry.Value + Vector3.forward *
                        (direction * Mathf.Max(0f, breakSlideDistance) * eased);
                }
                yield return null;
            }

            // Off the floor means switched off too; SlideFloorIn and RestoreOtherUi switch them back on.
            foreach (Transform target in floorSlideOrigins.Keys)
                if (target != null) target.gameObject.SetActive(false);
        }

        private IEnumerator SlideFloorIn()
        {
            if (floorSlideOrigins.Count == 0) yield break;
            var startPositions = new Dictionary<Transform, Vector3>();
            foreach (KeyValuePair<Transform, Vector3> entry in floorSlideOrigins)
            {
                Transform target = entry.Key;
                if (target == null) continue;
                startPositions.Add(target, target.position);
                if (previousVisibility.TryGetValue(target.gameObject, out bool wasVisible))
                    target.gameObject.SetActive(wasVisible);
                // Startup fades wait for the wall page and would make this slide invisible.
                foreach (FloorTableFade fade in target.GetComponentsInChildren<FloorTableFade>())
                    fade.CompleteReveal();
                foreach (CustomerSlotsFade fade in target.GetComponentsInChildren<CustomerSlotsFade>())
                    fade.CompleteReveal();
                foreach (FloorDecorFade fade in target.GetComponentsInChildren<FloorDecorFade>())
                    fade.CompleteReveal();
            }

            float elapsed = 0f;
            float duration = Mathf.Max(0.01f, breakSlideDuration);
            while (elapsed < duration)
            {
                elapsed = Mathf.Min(duration, elapsed + Time.unscaledDeltaTime);
                float progress = elapsed / duration;
                float eased = progress * progress * (3f - 2f * progress);
                foreach (KeyValuePair<Transform, Vector3> entry in startPositions)
                    if (entry.Key != null)
                        entry.Key.position = Vector3.Lerp(entry.Value, floorSlideOrigins[entry.Key], eased);
                yield return null;
            }
        }

        private void OnEnable()
        {
            ResolveBreakFloorObjects();
            if (gameManager != null)
            {
                gameManager.MealWaveDisplayChanged += Refresh;
                if (menuTransition != null) gameManager.MealTransitionRequested += CoverBeforePhaseChange;
                gameManager.TeamScoreChanged += ScoreChanged;
                gameManager.PlayerScoreChanged += PlayerChanged;
                gameManager.PlayerMoneyDeposited += PlayerChanged;
            }
            Refresh();
        }

        // Open scenes can still have the old serialized component without the floor references.
        // Resolve only existing Arena children in this scene, including currently hidden objects.
        private void ResolveBreakFloorObjects()
        {
            var targets = new List<GameObject>();
            if (hideDuringBreak != null)
                foreach (GameObject target in hideDuringBreak)
                    if (target != null && !targets.Contains(target)) targets.Add(target);

            string[] names = { "BackgroundT1", "BackgroundT2", "CustomerSlots", "FoodStationSlots" };
            foreach (GameObject root in gameObject.scene.GetRootGameObjects())
            {
                foreach (Transform candidate in root.GetComponentsInChildren<Transform>(true))
                {
                    if (candidate.name != "Arena") continue;
                    foreach (string childName in names)
                    {
                        Transform child = candidate.Find(childName);
                        if (child != null && !targets.Contains(child.gameObject))
                            targets.Add(child.gameObject);
                    }
                }
            }
            hideDuringBreak = targets.ToArray();
        }

        private void OnDisable()
        {
            if (pendingCover != null) StopCoroutine(pendingCover);
            pendingCover = null;
            if (earlyFloorSlide != null) StopCoroutine(earlyFloorSlide);
            earlyFloorSlide = null;
            earlySliding = false;
            if (transition != null) StopCoroutine(transition);
            transition = null;
            menuTransition?.Hide();
            gameManager?.SetPhasePresentationPaused(false);
            previousPhase = MealWavePhase.NotStarted;
            previousWave = -1;
            requestedPanel = null;
            exclusivePanel = null;
            topHudVisibility?.SetReportVisible(false);
            RestoreOtherUi();
            if (gameManager != null)
            {
                gameManager.MealWaveDisplayChanged -= Refresh;
                gameManager.MealTransitionRequested -= CoverBeforePhaseChange;
                gameManager.TeamScoreChanged -= ScoreChanged;
                gameManager.PlayerScoreChanged -= PlayerChanged;
                gameManager.PlayerMoneyDeposited -= PlayerChanged;
            }
            breakPanel?.SetActive(false);
            resultsPanel?.SetActive(false);
            Action finishPendingChange = coveredPhaseChange;
            coveredPhaseChange = null;
            finishPendingChange?.Invoke();
        }

        private void CoverBeforePhaseChange(string heading, Action changePhase)
        {
            if (transition != null) StopCoroutine(transition);
            transition = null;
            coveredPhaseChange = changePhase;
            pendingCover = StartCoroutine(CoverPendingPhase(heading));
        }

        private IEnumerator CoverPendingPhase(string heading)
        {
            if (menuTransition != null) yield return menuTransition.Cover(heading);
            Action changePhase = coveredPhaseChange;
            coveredPhaseChange = null;
            pendingCover = null;
            changePhase?.Invoke();
        }

        private void ScoreChanged(int value) => Refresh();
        private void PlayerChanged(int playerId, int value) => Refresh();

        public void Refresh()
        {
            bool enabledWaves = gameManager != null && gameManager.UsesMealWaves;
            bool intermission = enabledWaves && gameManager.CurrentMealWavePhase == MealWavePhase.Intermission;
            bool complete = enabledWaves && gameManager.CurrentMealWavePhase == MealWavePhase.Completed;
            bool active = enabledWaves && gameManager.CurrentMealWavePhase == MealWavePhase.Active;
            bool minigame = enabledWaves && gameManager.CurrentMealWavePhase == MealWavePhase.Minigame;
            bool phaseChanged = enabledWaves && (previousPhase != gameManager.CurrentMealWavePhase ||
                previousWave != gameManager.CurrentWaveNumber);
            bool showMenu = menuTransition != null && phaseChanged && (active || intermission || complete || minigame);
            if (enabledWaves)
            {
                previousPhase = gameManager.CurrentMealWavePhase;
                previousWave = gameManager.CurrentWaveNumber;
            }
            GameObject nextExclusivePanel = complete ? resultsPanel : intermission ? breakPanel : null;
            if (exclusivePanel != null) HideOtherUi(exclusivePanel);
            if (complete) RefreshResults();
            else resultRevealStarted = false;
            if (requestedPanel == nextExclusivePanel && !showMenu) return;
            requestedPanel = nextExclusivePanel;
            if (transition != null) StopCoroutine(transition);
            string heading = complete ? "SERVICE RESULTS" : intermission ? "SERVICE BREAK" : minigame ? "MINI GAMES" :
                gameManager != null ? gameManager.CurrentWaveName : string.Empty;
            transition = StartCoroutine(TransitionTo(nextExclusivePanel, showMenu, heading));
        }

        private IEnumerator TransitionTo(GameObject nextPanel, bool showMenu, string heading)
        {
            bool returnFloor = nextPanel == null && gameManager != null &&
                gameManager.CurrentMealWavePhase == MealWavePhase.Active && floorSlideOrigins.Count > 0;
            gameManager?.SetPhasePresentationPaused(showMenu || returnFloor);
            if (showMenu) yield return menuTransition.Cover(heading);
            // Tables put away early during clearing have no panel yet and must not snap back for the break.
            if (exclusivePanel != nextPanel && previousVisibility.Count > 0 && (exclusivePanel != null || returnFloor))
            {
                if (exclusivePanel != null) yield return FadePanel(exclusivePanel, false);
                exclusivePanel = null;
                // Keep the groups at their offscreen positions until their return animation finishes.
                if (returnFloor) yield return SlideFloorIn();
                RestoreOtherUi();
            }
            topHudVisibility?.SetReportVisible(nextPanel != null);
            if (nextPanel != null)
            {
                // The final results clear the floor tables and food stations the same way the break does.
                if (nextPanel == breakPanel || nextPanel == resultsPanel) yield return SlideFloorOut();
                exclusivePanel = nextPanel;
                HideOtherUi(nextPanel);
                yield return FadePanel(nextPanel, true);
            }
            if (showMenu) yield return menuTransition.Reveal(returnFloor);
            else menuTransition?.Hide();
            gameManager?.SetPhasePresentationPaused(false);
            transition = null;
        }

        private static IEnumerator FadePanel(GameObject panel, bool visible)
        {
            ReportPanelTransition animation = panel.GetComponent<ReportPanelTransition>();
            if (animation != null) yield return animation.Fade(visible);
            else panel.SetActive(visible);
        }

        // The customer's name, or "Player N" when the launcher has none or the name holds an emoji or
        // other symbol that would show as empty boxes. Thai and Latin letters always pass: the label's
        // font draws Thai through its fallback font, which a font-asset lookup did not always report.
        private static string ResultName(int playerId)
        {
            string fallback = $"Player {playerId}";
            string name = CustomerNames.ForPlayer(playerId, fallback, 12);
            // A name that was only emoji comes from the launcher kit as "PlayerN"; it reads "Player N" here too.
            if (name == $"Player{playerId}") return fallback;
            return HasSymbol(name) ? fallback : name;
        }

        // True for emoji (surrogate pairs) and pictographic symbols; letters, Thai marks, digits and
        // ordinary punctuation such as the shortening "…" are fine.
        private static bool HasSymbol(string text)
        {
            foreach (char letter in text)
            {
                if (char.IsSurrogate(letter)) return true;
                if (char.GetUnicodeCategory(letter) == System.Globalization.UnicodeCategory.OtherSymbol) return true;
            }
            return false;
        }

        private void RefreshResults()
        {
            bool animateScores = resultReveal != null && resultReveal.enabled;
            rankedPlayerIds.Clear();
            if (playerSpawner != null)
            {
                // Ready selection leaves unselected tags at PlayerId 0; they have no result row.
                // Assigned players remain in the standings even when offline or on zero points.
                foreach (UWBPlayerController player in playerSpawner.SpawnedPlayers)
                {
                    if (player != null && player.PlayerId > 0 && !rankedPlayerIds.Contains(player.PlayerId))
                        rankedPlayerIds.Add(player.PlayerId);
                }
            }
            rankedPlayerIds.Sort(ComparePlayerScores);
            // Arrange the rows for this many players before the reveal records their places.
            resultLayout?.Apply(Mathf.Min(rankedPlayerIds.Count, resultRows.Length));
            rowScores.Clear();
            string shownNames = "";
            for (int i = 0; i < resultRows.Length; i++)
            {
                bool hasPlayer = i < rankedPlayerIds.Count;
                if (resultRows[i] != null) resultRows[i].SetActive(hasPlayer);
                int score = hasPlayer ? gameManager.GetPlayerScore(rankedPlayerIds[i]) : 0;
                rowScores.Add(score);
                if (!hasPlayer) continue;
                if (resultNames[i] != null)
                {
                    resultNames[i].text = ResultName(rankedPlayerIds[i]);
                    shownNames += resultNames[i].text + "|";
                }
                if (!animateScores && resultScores[i] != null) resultScores[i].text = score.ToString();
            }

            if (shownNames != fittedResultNames)
            {
                fittedResultNames = shownNames;
                SharedTextSize.Fit(resultNames, Mathf.Min(rankedPlayerIds.Count, resultNames.Length));
            }

            // With the reveal sequence, the scores count up from zero in order; it starts once per result screen.
            if (animateScores)
            {
                if (resultRevealStarted)
                {
                    resultReveal.RefreshScores(gameManager.PlayerScoreTotal, gameManager.FinalLeftoverBonus,
                        gameManager.TeamScore, rowScores, gameManager.TeamPenalty, gameManager.TeamOnlyScore);
                    return;
                }
                resultRevealStarted = true;
                resultReveal.Play(gameManager.PlayerScoreTotal, gameManager.FinalLeftoverBonus,
                    gameManager.TeamScore, rowScores, gameManager.TeamPenalty, gameManager.TeamOnlyScore);
                return;
            }

            if (resultScoreText != null) resultScoreText.text = gameManager.TeamScore.ToString();
            // Keep the same breakdown when the reveal component is disabled.
            if (resultBonusText != null)
                resultBonusText.text = ResultScoreText.Format(gameManager.PlayerScoreTotal, gameManager.TeamPenalty,
                    gameManager.FinalLeftoverBonus, gameManager.TeamOnlyScore);
        }

        private int ComparePlayerScores(int firstPlayerId, int secondPlayerId)
        {
            int scoreOrder = gameManager.GetPlayerScore(secondPlayerId).CompareTo(gameManager.GetPlayerScore(firstPlayerId));
            return scoreOrder != 0 ? scoreOrder : firstPlayerId.CompareTo(secondPlayerId);
        }
    }
}
