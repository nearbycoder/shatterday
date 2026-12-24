using System;
using UnityEngine;
using UnityEngine.UIElements;

namespace Shatterday.UI
{
    /// <summary>Creates the single UI Toolkit document all screens live in.</summary>
    public class UIRoot : MonoBehaviour
    {
        public static UIRoot Instance { get; private set; }
        public VisualElement Root { get; private set; }
        public UIDocument Doc { get; private set; }
        public Font DisplayFont { get; private set; }
        public Font BodyFont { get; private set; }

        void Awake()
        {
            Instance = this;
            var ps = ScriptableObject.CreateInstance<PanelSettings>();
            ps.name = "ShatterdayPanel";
            ps.scaleMode = PanelScaleMode.ScaleWithScreenSize;
            ps.referenceResolution = new Vector2Int(1600, 900);
            ps.screenMatchMode = PanelScreenMatchMode.MatchWidthOrHeight;
            ps.match = 0.5f;
            ps.sortingOrder = 10;
            var theme = Resources.Load<ThemeStyleSheet>("UI/ShatterdayTheme");
            if (theme) ps.themeStyleSheet = theme;
            ps.clearColor = false;
            if (Core.Web.On)
            {
                // a browser lends the game no system fonts, and ours have no arrows, stars, ticks or pad letters
                var symbols = Resources.Load<Font>("Fonts/ShatterdaySymbols");
                var text = ScriptableObject.CreateInstance<PanelTextSettings>();
                if (symbols) text.fallbackFontAssets = new System.Collections.Generic.List<UnityEngine.TextCore.Text.FontAsset> { UnityEngine.TextCore.Text.FontAsset.CreateFontAsset(symbols) };
                ps.textSettings = text;
            }

            Doc = gameObject.AddComponent<UIDocument>();
            Doc.panelSettings = ps;
            Root = Doc.rootVisualElement;
            var uss = Resources.Load<StyleSheet>("UI/shatterday");
            if (uss) Root.styleSheets.Add(uss);
            Root.AddToClassList("root");
            Root.pickingMode = PickingMode.Ignore;
            DisplayFont = Resources.Load<Font>("Fonts/LilitaOne-Regular");
            BodyFont = Resources.Load<Font>("Fonts/Nunito");
            if (BodyFont) Root.style.unityFontDefinition = FontDefinition.FromFont(BodyFont);
            ApplyTextScale();
            Core.Settings.Changed += ApplyTextScale;
            gameObject.AddComponent<PadMenus>();
            // a browser window can be any shape: narrower than a screen, the layout goes by the width, or it runs together
            if (Core.Web.On) Root.RegisterCallback<GeometryChangedEvent>(_ =>
                ps.match = 0.5f * Mathf.InverseLerp(1.2f, 1.6f, Screen.width / Mathf.Max(1f, Screen.height)));
        }

        void OnDestroy() => Core.Settings.Changed -= ApplyTextScale;

        void ApplyTextScale()
        {
            if (Doc && Doc.panelSettings) Doc.panelSettings.scale = Mathf.Clamp(Core.Settings.Current.textScale, 0.8f, 1.4f);
        }

        public static bool PointerOverUI(Vector2 screenPos)
        {
            if (Instance == null || Instance.Root?.panel == null) return false;
            var p = RuntimePanelUtils.ScreenToPanel(Instance.Root.panel, new Vector2(screenPos.x, Screen.height - screenPos.y));
            var picked = Instance.Root.panel.Pick(p);
            return picked != null && picked != Instance.Root;
        }
    }

    /// <summary>Terse element builders.</summary>
    public static class UIKit
    {
        public static VisualElement El(string cls = null, VisualElement parent = null)
        {
            var e = new VisualElement();
            if (!string.IsNullOrEmpty(cls)) foreach (var c in cls.Split(' ')) e.AddToClassList(c);
            parent?.Add(e);
            return e;
        }

        public static Label Text(string text, string cls = null, VisualElement parent = null, bool display = false)
        {
            var l = new Label(text);
            if (!string.IsNullOrEmpty(cls)) foreach (var c in cls.Split(' ')) l.AddToClassList(c);
            if (display) Display(l);
            parent?.Add(l);
            return l;
        }

        public static Button Btn(string text, Action onClick, string cls = "btn", VisualElement parent = null)
        {
            var b = new Button(() => { Audio.Sfx.Play("ui_click"); onClick?.Invoke(); }) { text = text };
            foreach (var c in cls.Split(' ')) b.AddToClassList(c);
            Display(b);
            parent?.Add(b);
            return b;
        }

        public static T Display<T>(T e) where T : VisualElement
        {
            var f = UIRoot.Instance ? UIRoot.Instance.DisplayFont : null;
            if (f) e.style.unityFontDefinition = FontDefinition.FromFont(f);
            return e;
        }

        public static (VisualElement bar, VisualElement fill) Bar(string cls, string fillCls = null, VisualElement parent = null)
        {
            var bar = El("bar " + (cls ?? ""), parent);
            var fill = El("bar-fill " + (fillCls ?? ""), bar);
            return (bar, fill);
        }

        public static void SetFill(VisualElement fill, float t)
        {
            fill.style.width = Length.Percent(Mathf.Clamp01(t) * 100f);
        }

        public static VisualElement Pips(int level, int max, VisualElement parent = null)
        {
            var p = El("pips", parent);
            for (int i = 0; i < max; i++) El(i < level ? "pip on" : "pip", p);
            return p;
        }

        public static string Money(long v) => "$" + v.ToString("N0");
        public static string Money(double v) => "$" + Math.Round(v).ToString("N0");
        /// <summary>"1 unit", "12 units" (the shift report said "1 units", eval15).</summary>
        public static string Units(double n) => Math.Round(n) == 1 ? "1 unit" : Math.Round(n).ToString("N0") + " units";

        public static void Show(VisualElement e, bool show)
        {
            if (e == null) return;
            e.style.display = show ? DisplayStyle.Flex : DisplayStyle.None;
        }
    }
}
