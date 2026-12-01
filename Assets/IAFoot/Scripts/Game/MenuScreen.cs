using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace IAFoot.Game
{
    /// <summary>Menu principal : mode, adversaire, coéquipiers (2v2 et 3v3) et durée, puis lancement du match.</summary>
    public class MenuScreen : MonoBehaviour
    {
        const float RowHeight = 78f;
        const float RowSpacing = 14f;
        const float PanelWidth = 1010f;
        const float Padding = 44f;
        const float LabelWidth = 210f;
        const float ChoiceSpacing = 10f;

        const string Controls =
            "<b>CLAVIER + SOURIS</b>\n" +
            "ZQSD : bouger     Souris : s'orienter\n" +
            "Clic gauche : tirer (maintenir pour charger)\n" +
            "Clic droit : tacler     Espace : sauter     Échap : pause\n\n" +
            "<b>MANETTE</b>\n" +
            "Stick gauche : bouger     Stick droit : s'orienter\n" +
            "RT ou A : tirer (maintenir pour charger)\n" +
            "B : tacler     Y : sauter     Start : pause";

        [SerializeField] AICatalog catalog;
        [SerializeField] GameUITheme theme = new GameUITheme();

        GameUI ui;
        RectTransform rows;
        Button playButton;
        Button quitButton;
        readonly Dictionary<string, Button> buttons = new Dictionary<string, Button>();

        /// <summary>Configuration par l'outil éditeur.</summary>
        public void Configure(AICatalog aiCatalog, GameUITheme uiTheme)
        {
            catalog = aiCatalog;
            theme = uiTheme;
        }

        void Start()
        {
            Time.timeScale = 1f;
            Cursor.visible = true;
            Cursor.lockState = CursorLockMode.None;

            ui = new GameUI("MenuCanvas", theme, 10);
            RectTransform panel = ui.Panel(ui.Root, theme.panel);
            panel.anchorMin = new Vector2(0f, 0f);
            panel.anchorMax = new Vector2(0f, 1f);
            panel.pivot = new Vector2(0f, 0.5f);
            panel.sizeDelta = new Vector2(PanelWidth, -72f);
            panel.anchoredPosition = new Vector2(36f, 0f);

            Text title = ui.Label(panel, "IA FOOT", 116, theme.accent, TextAnchor.UpperLeft, true);
            GameUI.Place(title.rectTransform, new Vector2(0f, 1f), new Vector2(Padding, -18f), new Vector2(700f, 150f));
            Text subtitle = ui.Label(panel, "Affronte une IA entraînée par renforcement", 32, theme.mutedText, TextAnchor.UpperLeft);
            GameUI.Place(subtitle.rectTransform, new Vector2(0f, 1f), new Vector2(Padding, -178f), new Vector2(900f, 44f));

            rows = GameUI.NewChild("Rows", panel);
            GameUI.Place(rows, new Vector2(0f, 1f), new Vector2(Padding, -252f), new Vector2(PanelWidth - 2f * Padding, 600f));

            playButton = ui.Button(panel, "JOUER", 56, true, Play, true);
            GameUI.Place((RectTransform)playButton.transform, new Vector2(0f, 0f), new Vector2(Padding, 40f), new Vector2(640f, 120f));
            quitButton = ui.Button(panel, "Quitter", 34, false, Quit);
            GameUI.Place((RectTransform)quitButton.transform, new Vector2(1f, 0f), new Vector2(-Padding, 40f), new Vector2(260f, 120f));

            RectTransform help = ui.Panel(ui.Root, theme.panel);
            GameUI.Place(help, new Vector2(1f, 0f), new Vector2(-36f, 36f), new Vector2(800f, 344f));
            GameUI.Stretch(ui.Label(help, Controls, 27, theme.text).rectTransform, 30f);

            Refresh(null);
            GameUI.Select(playButton);
        }

        void Update() => GameUI.KeepSelection(playButton);

        // ------------------------------------------------------------------ Choix

        /// <summary>Reconstruit les lignes (les IA proposées dépendent du mode) et garde la sélection sur `focus`.</summary>
        void Refresh(string focus)
        {
            MatchSettings.Validate(catalog);
            for (int i = rows.childCount - 1; i >= 0; i--)
            {
                GameObject old = rows.GetChild(i).gameObject;
                old.SetActive(false); // Destroy attend la fin de l'image : sans cela, la navigation trouverait l'ancien bouton
                Destroy(old);
            }
            buttons.Clear();

            int size = MatchSettings.TeamSize;
            int row = 0;
            var grid = new List<List<Button>>();

            var modes = new List<Choice>();
            for (int n = 1; n <= MatchSettings.MaxTeamSize; n++)
            {
                int value = n;
                modes.Add(new Choice($"mode{n}", $"{n} v {n}", n == size, () => MatchSettings.TeamSize = value));
            }
            grid.Add(AddRow(row++, "Mode", modes));

            grid.Add(AddRow(row++, "Adversaire",
                AIChoices("opponent", MatchSettings.Opponent, id => MatchSettings.Opponent = id)));
            for (int i = 0; i < size - 1; i++)
            {
                int index = i;
                string label = size == 2 ? "Coéquipier" : $"Coéquipier {i + 1}";
                grid.Add(AddRow(row++, label,
                    AIChoices($"mate{i}", MatchSettings.Teammates[i], id => MatchSettings.Teammates[index] = id)));
            }

            var durations = new List<Choice>();
            foreach (int minutes in MatchSettings.DurationsInMinutes)
            {
                int value = minutes;
                durations.Add(new Choice($"time{minutes}", $"{minutes} min", minutes == MatchSettings.DurationInMinutes,
                    () => MatchSettings.DurationInMinutes = value));
            }
            grid.Add(AddRow(row, "Durée", durations));

            playButton.interactable = MatchSettings.Opponent != null;
            grid.Add(new List<Button> { playButton, quitButton });
            GameUI.LinkRows(grid);
            if (focus != null && buttons.TryGetValue(focus, out Button button))
                GameUI.Select(button);
        }

        List<Choice> AIChoices(string key, string selected, Action<string> choose)
        {
            var choices = new List<Choice>();
            foreach (AIEntry entry in catalog.entries)
            {
                if (!entry.IsShown(MatchSettings.TeamSize))
                    continue;
                string id = entry.id;
                bool available = entry.IsAvailable(MatchSettings.TeamSize);
                string label = available ? entry.displayName
                    : $"<size=28>{entry.displayName}</size>\n<size=21>Indisponible</size>";
                choices.Add(new Choice($"{key}_{id}", label, id == selected, available ? () => choose(id) : (Action)null));
            }
            return choices;
        }

        List<Button> AddRow(int index, string label, List<Choice> choices)
        {
            var row = new List<Button>();
            float y = -index * (RowHeight + RowSpacing);
            float width = rows.sizeDelta.x;
            Text text = ui.Label(rows, label, 34, theme.text);
            GameUI.Place(text.rectTransform, new Vector2(0f, 1f), new Vector2(0f, y), new Vector2(LabelWidth, RowHeight));

            float available = width - LabelWidth;
            float choiceWidth = (available - ChoiceSpacing * (choices.Count - 1)) / choices.Count;
            for (int i = 0; i < choices.Count; i++)
            {
                Choice choice = choices[i];
                Action onClick = choice.Apply == null ? (Action)null : () =>
                {
                    choice.Apply();
                    Refresh(choice.Key);
                };
                Button button = ui.Button(rows, choice.Label, 33, choice.Selected, onClick);
                GameUI.Place((RectTransform)button.transform, new Vector2(0f, 1f),
                    new Vector2(LabelWidth + i * (choiceWidth + ChoiceSpacing), y), new Vector2(choiceWidth, RowHeight));
                buttons[choice.Key] = button;
                row.Add(button);
            }
            return row;
        }

        static void Play() => SceneManager.LoadScene(MatchSettings.MatchScene);

        static void Quit()
        {
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#else
            Application.Quit();
#endif
        }

        readonly struct Choice
        {
            public readonly string Key;
            public readonly string Label;
            public readonly bool Selected;
            /// <summary>Null : choix affiché mais indisponible.</summary>
            public readonly Action Apply;

            public Choice(string key, string label, bool selected, Action apply)
            {
                Key = key;
                Label = label;
                Selected = selected;
                Apply = apply;
            }
        }
    }
}
