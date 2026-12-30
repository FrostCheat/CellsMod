using System;
using System.Globalization;
using System.Reflection;
using UnityEngine;

namespace CellToSingularityMod
{
    public static class ModEntry
    {
        private static bool initialized;
        public static void Initialize()
        {
            if (initialized) return;
            initialized = true;
            GameObject host = new GameObject("CellToSingularityModHost");
            UnityEngine.Object.DontDestroyOnLoad(host);
            host.AddComponent<CurrencyOverlay>();
            Debug.Log("[CellToSingularityMod] Initialized without BepInEx.");
        }
    }

    public class CurrencyOverlay : MonoBehaviour
    {
        private bool visible;
        private string darwinium = "1000";
        private string logits = "1000";
        private string message = "Listo";
        private Rect rect = new Rect(30, 80, 300, 270);
        private string darwiniumCount, logitsCount;
        private float nextRead;
        private GUIStyle window, title, label, field, button, group;
        private Type darwiniumController;
        private Type logitsController;
        private MethodInfo getDarwinium, modifyDarwinium, getLogits, modifyLogits, save;

        private void Awake()
        {
            Assembly game = typeof(CurrencyOverlay).Assembly;
            foreach (Assembly a in AppDomain.CurrentDomain.GetAssemblies())
            {
                Type t = a.GetType("DarwiniumDebugMenuController");
                if (t != null) { darwiniumController = t; game = a; break; }
            }
            logitsController = game.GetType("DooberAndLogitsDebugMenuController");
            if (darwiniumController != null)
            {
                getDarwinium = darwiniumController.GetMethod("GetDarwiniumCount", BindingFlags.Public | BindingFlags.Static);
                modifyDarwinium = darwiniumController.GetMethod("ModifyDarwiniumAmount", BindingFlags.Public | BindingFlags.Static);
            }
            if (logitsController != null)
            {
                getLogits = logitsController.GetMethod("GetLogitsCount", BindingFlags.Public | BindingFlags.Static);
                modifyLogits = logitsController.GetMethod("ModifyLogits", BindingFlags.Public | BindingFlags.Static);
            }
            Type saveType = game.GetType("SaveSystem");
            if (saveType != null) save = saveType.GetMethod("SaveGame", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
            Debug.Log("[CellToSingularityMod] Currency methods: Darwinium=" + (modifyDarwinium != null) + ", Logits=" + (modifyLogits != null));
        }

        private void Update()
        {
            if (Input.GetKeyDown(KeyCode.F6)) { visible = !visible; nextRead = 0; }
            if (!visible || Time.unscaledTime < nextRead) return;
            nextRead = Time.unscaledTime + 0.25f;
            darwiniumCount = Read(getDarwinium);
            logitsCount = Read(getLogits);
        }

        private void OnGUI()
        {
            if (!visible) return;
            if (window == null) CreateStyles();
            rect = GUI.Window(771903, rect, Draw, GUIContent.none, window);
        }

        private void CreateStyles()
        {
            Color face = new Color32(240, 240, 240, 255), edge = new Color32(173, 173, 173, 255);
            Font font = Font.CreateDynamicFontFromOSFont("Segoe UI", 12);

            label = new GUIStyle { font = font, fontSize = 12, alignment = TextAnchor.MiddleLeft, clipping = TextClipping.Clip };
            label.normal.textColor = Color.black;
            window = Box(face, new Color32(0, 120, 215, 255));
            group = Box(face, new Color32(210, 210, 210, 255));
            title = new GUIStyle(label);
            title.normal.background = Fill(Color.white, Color.white);
            title.padding.left = 8;

            field = new GUIStyle(label) { border = new RectOffset(1, 1, 1, 1), padding = new RectOffset(5, 5, 0, 0) };
            field.normal.background = field.hover.background = Fill(Color.white, edge);
            field.focused.background = Fill(Color.white, new Color32(0, 120, 215, 255));
            field.hover.textColor = field.focused.textColor = Color.black;

            button = new GUIStyle(label) { alignment = TextAnchor.MiddleCenter, border = new RectOffset(1, 1, 1, 1) };
            button.normal.background = Fill(new Color32(225, 225, 225, 255), edge);
            button.hover.background = Fill(new Color32(229, 241, 251, 255), new Color32(0, 120, 215, 255));
            button.active.background = Fill(new Color32(204, 228, 247, 255), new Color32(0, 84, 153, 255));
            button.hover.textColor = button.active.textColor = Color.black;
        }

        private static Texture2D Fill(Color color, Color edge)
        {
            var texture = new Texture2D(3, 3) { filterMode = FilterMode.Point, hideFlags = HideFlags.HideAndDontSave };
            for (int x = 0; x < 3; x++)
                for (int y = 0; y < 3; y++)
                    texture.SetPixel(x, y, x == 1 && y == 1 ? color : edge);
            texture.Apply();
            return texture;
        }

        private static GUIStyle Box(Color color, Color edge)
        {
            var style = new GUIStyle { border = new RectOffset(1, 1, 1, 1) };
            style.normal.background = style.onNormal.background = Fill(color, edge);
            return style;
        }

        private void Draw(int id)
        {
            GUI.Label(new Rect(1, 1, 298, 28), "CellsMod", title);
            if (GUI.Button(new Rect(269, 4, 26, 22), "X", button)) visible = false;
            DrawCurrency(36, "Darwinium", darwiniumCount, ref darwinium, modifyDarwinium);
            DrawCurrency(130, "Logits", logitsCount, ref logits, modifyLogits);
            if (GUI.Button(new Rect(188, 226, 104, 25), "Guardar partida", button)) SaveGame();
            GUI.Label(new Rect(8, 226, 176, 25), message, label);
            GUI.DragWindow(new Rect(0, 0, 265, 30));
        }

        private void DrawCurrency(float y, string name, string count, ref string input, MethodInfo modify)
        {
            GUI.Box(new Rect(8, y, 284, 86), GUIContent.none, group);
            GUI.Label(new Rect(16, y + 4, 268, 20), name + ": " + count, label);
            input = GUI.TextField(new Rect(16, y + 26, 268, 23), input, field);
            if (GUI.Button(new Rect(100, y + 55, 88, 24), "Añadir", button)) Change(modify, input, false);
            if (GUI.Button(new Rect(196, y + 55, 88, 24), "Fijar valor", button)) Change(modify, input, true);
        }

        private static string Read(MethodInfo method)
        {
            if (method == null) return "No disponible";
            try { return Convert.ToString(method.Invoke(null, null), CultureInfo.InvariantCulture); }
            catch (Exception e) { return "Error: " + e.GetBaseException().Message; }
        }

        private void Change(MethodInfo method, string input, bool set)
        {
            if (method == null) { message = "Función no encontrada."; return; }
            double value;
            if (!double.TryParse(input, NumberStyles.Float, CultureInfo.InvariantCulture, out value) || double.IsNaN(value) || double.IsInfinity(value))
            { message = "Número no válido (usa punto)."; return; }
            try { method.Invoke(null, new object[] { value, set }); SaveGame(); message = "Valor actualizado."; nextRead = 0; }
            catch (Exception e) { message = "Error: " + e.GetBaseException().Message; Debug.LogError(e); }
        }

        private void SaveGame()
        {
            if (save == null) { message = "SaveSystem.SaveGame not found."; return; }
            try { save.Invoke(null, null); message = "Partida guardada."; }
            catch (Exception e) { message = "Error al guardar: " + e.GetBaseException().Message; Debug.LogError(e); }
        }
    }
}
