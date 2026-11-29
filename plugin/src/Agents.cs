using System.Collections.Generic;
using UnityEngine;

namespace PPGBridge
{
    // Аватар агента: парящий квадрат с именем сверху. Не физический объект и не трогает курсор игрока.
    class Agent
    {
        static Sprite square;
        public string Name;
        Color color;
        GameObject body;
        Vector2 pos, target;
        string bubble, status;
        float bubbleUntil, statusUntil;

        public Agent(int id)
        {
            Name = "Agent " + id;
            color = Color.HSVToRGB(id * 0.37f % 1, 0.55f, 1);
        }

        public object Hello(string name, string hex)
        {
            if (!string.IsNullOrWhiteSpace(name)) Name = name.Trim();
            if (hex != null && ColorUtility.TryParseHtmlString(hex, out var c)) color = c;
            if (body) Object.Destroy(body);
            body = null;
            EnsureBody();
            Say("Привет! Я " + Name);
            return new { name = Name, bridge = Plugin.Version, game = Application.version, sandbox = Global.main != null };
        }

        void EnsureBody()
        {
            if (body) return;
            if (!square)
            {
                var tex = new Texture2D(1, 1);
                tex.SetPixel(0, 0, Color.white);
                tex.Apply();
                square = Sprite.Create(tex, new Rect(0, 0, 1, 1), new Vector2(0.5f, 0.5f), 1);
            }
            body = new GameObject("PPGBridge.Agent." + Name);
            Object.DontDestroyOnLoad(body);
            Layer(body.transform, Color.black, 0.62f, 1000);
            Layer(body.transform, color, 0.5f, 1001);
            var cam = Camera.main;
            pos = target = cam ? (Vector2)cam.transform.position : Vector2.zero;
            body.transform.position = pos;
        }

        static void Layer(Transform parent, Color c, float size, int order)
        {
            var go = new GameObject("square");
            go.transform.SetParent(parent, false);
            go.transform.localScale = Vector3.one * size;
            var sr = go.AddComponent<SpriteRenderer>();
            sr.sprite = square;
            sr.color = c;
            sr.sortingLayerName = "Top";
            sr.sortingOrder = order;
        }

        // Аватар подлетает к месту действия, чтобы игрок видел, кто и что делает
        public void Act(Vector2 at, string what)
        {
            EnsureBody();
            target = at + new Vector2(0, 1.5f);
            status = what;
            statusUntil = Time.unscaledTime + 3;
        }

        public void Goto(Vector2 at)
        {
            EnsureBody();
            target = at;
        }

        public void Say(string text)
        {
            EnsureBody();
            bubble = text;
            bubbleUntil = Time.unscaledTime + 4 + (text ?? "").Length * 0.06f;
        }

        public void Tick()
        {
            if (!body) return;
            pos = Vector2.Lerp(pos, target, 1 - Mathf.Exp(-5 * Time.unscaledDeltaTime));
            body.transform.position = pos + new Vector2(0, Mathf.Sin(Time.unscaledTime * 3) * 0.08f);
        }

        public void Draw(GUIStyle label, GUIStyle small, GUIStyle speech)
        {
            var cam = Camera.main;
            if (!body || !cam) return;
            Vector3 s = cam.WorldToScreenPoint(body.transform.position + Vector3.up * 0.35f);
            if (s.z < 0) return;
            float x = s.x, y = Screen.height - s.y;

            Shadowed(new Rect(x - 150, y - 26, 300, 24), Name, label, color);
            if (status != null && Time.unscaledTime < statusUntil)
                Shadowed(new Rect(x - 150, y + 40, 300, 20), status, small, Color.white);
            if (bubble != null && Time.unscaledTime < bubbleUntil)
            {
                float h = speech.CalcHeight(new GUIContent(bubble), 280);
                GUI.Box(new Rect(x - 140, y - 32 - h, 280, h), bubble, speech);
            }
        }

        static void Shadowed(Rect r, string text, GUIStyle style, Color c)
        {
            GUI.color = Color.black;
            GUI.Label(new Rect(r.x + 1, r.y + 1, r.width, r.height), text, style);
            GUI.color = c;
            GUI.Label(r, text, style);
            GUI.color = Color.white;
        }

        public void Destroy()
        {
            if (body) Object.Destroy(body);
        }
    }

    static class Agents
    {
        static readonly Dictionary<int, Agent> all = new Dictionary<int, Agent>();
        static GUIStyle label, small, speech;

        public static Agent Get(int id) => all.TryGetValue(id, out var a) ? a : all[id] = new Agent(id);

        public static void Remove(int id)
        {
            if (!all.TryGetValue(id, out var a)) return;
            a.Destroy();
            all.Remove(id);
        }

        public static void Tick()
        {
            foreach (var a in all.Values) a.Tick();
        }

        public static void Draw()
        {
            if (all.Count == 0) return;
            if (label == null)
            {
                label = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleCenter, fontSize = 18, fontStyle = FontStyle.Bold };
                small = new GUIStyle(label) { fontSize = 12, fontStyle = FontStyle.Italic };
                speech = new GUIStyle(GUI.skin.box) { wordWrap = true, fontSize = 14, alignment = TextAnchor.MiddleCenter, padding = new RectOffset(10, 10, 6, 6) };
                speech.normal.textColor = Color.white;
            }
            foreach (var a in all.Values) a.Draw(label, small, speech);
        }
    }
}
