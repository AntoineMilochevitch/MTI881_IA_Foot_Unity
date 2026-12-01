using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;
using UnityEngine.UI;

namespace IAFoot.Game
{
    /// <summary>Couleurs et polices de l'interface du jeu (assignées dans les scènes par GameSceneBuilder).</summary>
    [Serializable]
    public class GameUITheme
    {
        public Font titleFont;
        public Font textFont;
        public Color accent = new Color(0.93f, 0.50f, 0.17f);
        public Color panel = new Color(0.07f, 0.13f, 0.24f, 0.93f);
        public Color button = new Color(0.19f, 0.28f, 0.43f);
        public Color disabled = new Color(0.13f, 0.18f, 0.28f);
        public Color text = new Color(0.97f, 0.98f, 1f);
        public Color mutedText = new Color(0.68f, 0.75f, 0.86f);
        public Color disabledText = new Color(0.50f, 0.56f, 0.67f);
    }

    /// <summary>
    /// Petite boîte à outils uGUI : l'interface du jeu est construite par code, avec des boutons utilisables à la
    /// souris, au clavier et à la manette. Le bouton sélectionné porte un contour blanc.
    /// </summary>
    public class GameUI
    {
        const int CornerRadius = 24;

        static Sprite roundedSprite;

        public readonly GameUITheme Theme;
        public readonly RectTransform Root;

        public GameUI(string name, GameUITheme theme, int sortingOrder)
        {
            Theme = theme;
            var go = new GameObject(name, typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            var canvas = go.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = sortingOrder;
            var scaler = go.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;
            Root = (RectTransform)go.transform;
            EnsureEventSystem();
        }

        static void EnsureEventSystem()
        {
            if (EventSystem.current || UnityEngine.Object.FindFirstObjectByType<EventSystem>())
                return;
            var go = new GameObject("EventSystem", typeof(EventSystem));
            // Actions par défaut : flèches / ZQSD / stick / croix pour naviguer, Entrée ou A pour valider.
            go.AddComponent<InputSystemUIInputModule>().AssignDefaultActions();
        }

        /// <summary>Sélectionne un bouton (contour blanc, point de départ de la navigation au clavier et à la manette).</summary>
        public static void Select(Selectable selectable)
        {
            if (selectable && EventSystem.current)
                EventSystem.current.SetSelectedGameObject(selectable.gameObject);
        }

        /// <summary>Un clic dans le vide ou un écran reconstruit perd la sélection : la manette ne pourrait plus naviguer.</summary>
        public static void KeepSelection(Selectable fallback)
        {
            EventSystem events = EventSystem.current;
            if (events && (!events.currentSelectedGameObject || !events.currentSelectedGameObject.activeInHierarchy))
                Select(fallback);
        }

        /// <summary>
        /// Navigation par lignes : gauche / droite dans la ligne, haut / bas vers le bouton le plus proche de la ligne
        /// voisine. La navigation automatique d'uGUI peut sauter des lignes quand les boutons ne sont pas alignés.
        /// </summary>
        public static void LinkRows(List<List<Button>> rows)
        {
            List<List<Button>> usable = rows.ConvertAll(row => row.FindAll(button => button.interactable));
            usable.RemoveAll(row => row.Count == 0);
            for (int r = 0; r < usable.Count; r++)
            {
                List<Button> row = usable[r];
                for (int i = 0; i < row.Count; i++)
                {
                    row[i].navigation = new Navigation
                    {
                        mode = Navigation.Mode.Explicit,
                        selectOnLeft = i > 0 ? row[i - 1] : null,
                        selectOnRight = i < row.Count - 1 ? row[i + 1] : null,
                        selectOnUp = r > 0 ? Nearest(usable[r - 1], row[i]) : null,
                        selectOnDown = r < usable.Count - 1 ? Nearest(usable[r + 1], row[i]) : null,
                    };
                }
            }
        }

        static Button Nearest(List<Button> row, Button from)
        {
            float x = CenterX(from);
            Button best = row[0];
            foreach (Button button in row)
            {
                if (Mathf.Abs(CenterX(button) - x) < Mathf.Abs(CenterX(best) - x))
                    best = button;
            }
            return best;
        }

        static float CenterX(Button button)
        {
            var rect = (RectTransform)button.transform;
            return rect.TransformPoint(rect.rect.center).x;
        }

        // ------------------------------------------------------------------ Éléments

        public RectTransform Panel(Transform parent, Color color, bool rounded = true)
        {
            var image = NewChild("Panel", parent).gameObject.AddComponent<Image>();
            image.color = color;
            if (rounded)
                Round(image);
            return image.rectTransform;
        }

        public Text Label(Transform parent, string content, int size, Color color, TextAnchor anchor = TextAnchor.MiddleLeft,
            bool title = false)
        {
            var label = NewChild("Label", parent).gameObject.AddComponent<Text>();
            label.font = title ? Theme.titleFont : Theme.textFont;
            label.fontSize = size;
            label.color = color;
            label.alignment = anchor;
            label.text = content;
            label.supportRichText = true;
            label.lineSpacing = 0.9f;
            label.raycastTarget = false;
            label.horizontalOverflow = HorizontalWrapMode.Wrap;
            label.verticalOverflow = VerticalWrapMode.Overflow;
            return label;
        }

        /// <summary>Bouton ; sans action, il est grisé et la navigation l'ignore.</summary>
        public Button Button(Transform parent, string content, int size, bool highlighted, Action onClick, bool title = false)
        {
            bool enabled = onClick != null;
            RectTransform rect = NewChild("Button " + content, parent);
            var frame = rect.gameObject.AddComponent<Image>();
            frame.color = Color.clear;
            Round(frame);

            RectTransform fill = Panel(rect, !enabled ? Theme.disabled : highlighted ? Theme.accent : Theme.button);
            Stretch(fill, 4f);
            fill.GetComponent<Image>().raycastTarget = false;

            Text label = Label(fill, content, size, enabled ? Theme.text : Theme.disabledText, TextAnchor.MiddleCenter, title);
            Stretch(label.rectTransform, 6f);

            var button = rect.gameObject.AddComponent<Button>();
            button.transition = Selectable.Transition.None;
            button.targetGraphic = frame;
            button.interactable = enabled;
            if (enabled)
            {
                button.onClick.AddListener(() => onClick());
                rect.gameObject.AddComponent<SelectionFrame>().Configure(frame, Color.white);
            }
            return button;
        }

        // ------------------------------------------------------------------ Placement

        public static RectTransform NewChild(string name, Transform parent)
        {
            var rect = (RectTransform)new GameObject(name, typeof(RectTransform)).transform;
            rect.SetParent(parent, false);
            return rect;
        }

        public static void Stretch(RectTransform rect, float margin)
        {
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = Vector2.one * margin;
            rect.offsetMax = Vector2.one * -margin;
        }

        /// <summary>Place un élément par rapport à un point du parent ((0,0) = en bas à gauche, (1,1) = en haut à droite).</summary>
        public static void Place(RectTransform rect, Vector2 anchor, Vector2 position, Vector2 size)
        {
            rect.anchorMin = rect.anchorMax = rect.pivot = anchor;
            rect.anchoredPosition = position;
            rect.sizeDelta = size;
        }

        // ------------------------------------------------------------------ Coins arrondis

        static void Round(Image image)
        {
            if (!roundedSprite)
                roundedSprite = CreateRoundedSprite();
            image.sprite = roundedSprite;
            image.type = Image.Type.Sliced;
            image.pixelsPerUnitMultiplier = 1.4f;
        }

        static Sprite CreateRoundedSprite()
        {
            const int size = CornerRadius * 2 + 2;
            var texture = new Texture2D(size, size, TextureFormat.RGBA32, false) { name = "Rounded", wrapMode = TextureWrapMode.Clamp };
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float dx = Mathf.Max(CornerRadius - (x + 0.5f), x + 0.5f - (size - CornerRadius), 0f);
                    float dy = Mathf.Max(CornerRadius - (y + 0.5f), y + 0.5f - (size - CornerRadius), 0f);
                    float alpha = Mathf.Clamp01(CornerRadius - Mathf.Sqrt(dx * dx + dy * dy) + 0.5f);
                    texture.SetPixel(x, y, new Color(1f, 1f, 1f, alpha));
                }
            }
            texture.Apply();
            return Sprite.Create(texture, new Rect(0f, 0f, size, size), new Vector2(0.5f, 0.5f), 100f, 0,
                SpriteMeshType.FullRect, Vector4.one * CornerRadius);
        }
    }

    /// <summary>
    /// Contour du bouton sélectionné. Bouger la souris sur un bouton le sélectionne aussi, mais pas une souris immobile
    /// sous laquelle un écran apparaît : elle volerait la sélection à quelqu'un qui joue à la manette.
    /// </summary>
    public class SelectionFrame : MonoBehaviour, ISelectHandler, IDeselectHandler, IPointerMoveHandler
    {
        Image frame;
        Color color;

        public void Configure(Image target, Color selectedColor)
        {
            frame = target;
            color = selectedColor;
        }

        public void OnSelect(BaseEventData eventData) => frame.color = color;

        public void OnDeselect(BaseEventData eventData) => frame.color = Color.clear;

        public void OnPointerMove(PointerEventData eventData)
        {
            if (eventData.IsPointerMoving() && EventSystem.current.currentSelectedGameObject != gameObject)
                GameUI.Select(GetComponent<Selectable>());
        }
    }
}
