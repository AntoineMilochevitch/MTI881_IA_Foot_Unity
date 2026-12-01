using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace IAFoot.Game
{
    /// <summary>Pause (Échap ou Start) et écran de fin de match. Le score et le chrono sont affichés par ScoreboardUI.</summary>
    public class MatchScreen : MonoBehaviour
    {
        /// <summary>Temps laissé au message « Victoire des ... » avant l'écran de fin.</summary>
        public const float EndScreenDelay = 2f;

        [SerializeField] MatchLauncher launcher;
        [SerializeField] GameUITheme theme = new GameUITheme();

        GameUI ui;
        GameObject current;
        Button firstButton;
        InputAction pause;
        bool matchOver;
        float endScreenTimer;

        /// <summary>Configuration par l'outil éditeur.</summary>
        public void Configure(MatchLauncher matchLauncher, GameUITheme uiTheme)
        {
            launcher = matchLauncher;
            theme = uiTheme;
        }

        void Start()
        {
            ui = new GameUI("MatchCanvas", theme, 20);
            launcher.Match.MatchEnded += OnMatchEnded;

            pause = new InputAction("Pause", InputActionType.Button);
            pause.AddBinding("<Keyboard>/escape");
            pause.AddBinding("<Gamepad>/start");
            pause.Enable();

            // La souris sert à viser : elle ne doit pas sortir de la fenêtre pendant le match.
            Cursor.lockState = CursorLockMode.Confined;
        }

        void OnDestroy()
        {
            pause?.Dispose();
            if (launcher && launcher.Match)
                launcher.Match.MatchEnded -= OnMatchEnded;
            Time.timeScale = 1f;
            Cursor.visible = true;
            Cursor.lockState = CursorLockMode.None;
        }

        void Update()
        {
            if (current)
                GameUI.KeepSelection(firstButton);

            if (matchOver)
            {
                if (!current && (endScreenTimer -= Time.unscaledDeltaTime) <= 0f)
                    ShowEndScreen();
                return;
            }

            if (pause.WasPressedThisFrame())
            {
                if (current)
                    Resume();
                else
                    ShowPause();
            }
        }

        void OnMatchEnded(TeamId? winner)
        {
            matchOver = true;
            endScreenTimer = EndScreenDelay;
        }

        void ShowPause()
        {
            Time.timeScale = 0f;
            Show("PAUSE", theme.text, null, ("Reprendre", Resume), ("Recommencer", Restart), ("Menu principal", BackToMenu));
        }

        void Resume()
        {
            Destroy(current);
            current = null;
            Time.timeScale = 1f;
            Cursor.lockState = CursorLockMode.Confined;
        }

        void ShowEndScreen()
        {
            MatchManager match = launcher.Match;
            int blue = match.GetScore(TeamId.Blue), red = match.GetScore(TeamId.Red);
            string title = blue > red ? "VICTOIRE !" : blue < red ? "DÉFAITE" : "MATCH NUL";
            Color color = blue > red ? theme.accent : theme.text;
            string opponent = launcher.Catalog.Find(MatchSettings.Opponent)?.displayName ?? "IA";
            Show(title, color, $"Toi {blue} - {red} {opponent}", ("Rejouer", Restart), ("Menu principal", BackToMenu));
        }

        void Show(string title, Color titleColor, string subtitle, params (string label, Action action)[] choices)
        {
            if (current)
                Destroy(current);
            Cursor.visible = true;
            Cursor.lockState = CursorLockMode.None;

            RectTransform shade = ui.Panel(ui.Root, new Color(0f, 0f, 0f, 0.45f), false);
            GameUI.Stretch(shade, 0f);
            current = shade.gameObject;

            const float buttonHeight = 100f, spacing = 16f;
            float headerHeight = subtitle != null ? 250f : 180f;
            var center = new Vector2(0.5f, 0.5f);
            RectTransform panel = ui.Panel(shade, theme.panel);
            GameUI.Place(panel, center, Vector2.zero,
                new Vector2(720f, headerHeight + choices.Length * (buttonHeight + spacing) + 34f));

            var top = new Vector2(0.5f, 1f);
            Text titleLabel = ui.Label(panel, title, 92, titleColor, TextAnchor.MiddleCenter, true);
            GameUI.Place(titleLabel.rectTransform, top, new Vector2(0f, -24f), new Vector2(680f, 140f));
            if (subtitle != null)
            {
                Text subtitleLabel = ui.Label(panel, subtitle, 42, theme.text, TextAnchor.MiddleCenter);
                GameUI.Place(subtitleLabel.rectTransform, top, new Vector2(0f, -168f), new Vector2(680f, 60f));
            }

            var rows = new List<List<Button>>();
            for (int i = 0; i < choices.Length; i++)
            {
                Button button = ui.Button(panel, choices[i].label, 40, i == 0, choices[i].action);
                GameUI.Place((RectTransform)button.transform, top, new Vector2(0f, -headerHeight - i * (buttonHeight + spacing)),
                    new Vector2(600f, buttonHeight));
                rows.Add(new List<Button> { button });
            }
            GameUI.LinkRows(rows);
            firstButton = rows[0][0];
            GameUI.Select(firstButton);
        }

        static void Restart() => SceneManager.LoadScene(MatchSettings.MatchScene);

        static void BackToMenu() => SceneManager.LoadScene(MatchSettings.MenuScene);
    }
}
