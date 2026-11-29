using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace PPGBridge
{
    // Все команды выполняются в главном потоке. Позиции везде в мировых единицах: [x, y], ось y смотрит вверх.
    static class Commands
    {
        const StringComparison NoCase = StringComparison.OrdinalIgnoreCase;

        // Псевдонимы → классы инструментов игры. Можно передать и имя класса напрямую ("SteelBindingTool").
        static readonly Dictionary<string, string> WireTools = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["copper"] = "CopperWireTool", ["rope"] = "RopeTool", ["cable"] = "CableWireTool", ["chain"] = "ChainWireTool",
            ["rigid"] = "RigidWireTool", ["spring"] = "SpringWireTool", ["strong_spring"] = "StrongSpringWireTool",
            ["fixed"] = "FixedCableTool", ["steel_binding"] = "SteelBindingTool", ["wooden_binding"] = "WoodenBindingTool",
            ["wood_strut"] = "WoodStrutTool", ["heat_pipe"] = "HeatPipeTool", ["activation"] = "UseWireTool",
            ["activation_red"] = "RedUseWireTool", ["activation_blue"] = "BlueUseWireTool", ["iv"] = "BloodWireTool",
            ["bandage"] = "BandageWireTool",
        };

        public static object Run(Agent agent, string cmd, JObject a)
        {
            switch (cmd)
            {
                case "hello": return agent.Hello((string)a["name"], (string)a["color"]);
                case "ping": return new { bridge = Plugin.Version, game = Application.version, sandbox = Global.main != null };
            }
            if (!Global.main) throw new Exception("Песочница не загружена: открой карту в игре");
            switch (cmd)
            {
                case "scene": return Scene(a);
                case "look": return Look(a);
                case "catalog": return Catalog(a);
                case "ground": return new { y = Ground((float)a["x"], (float?)a["y"]) };
                case "spawn": return Spawn(agent, a);
                case "delete": return Delete(agent, a);
                case "clear": return Clear();
                case "move": return Move(agent, a);
                case "set": return Set(agent, a);
                case "activate": return Activate(agent, a);
                case "wire": return Wire(agent, a);
                case "say": agent.Say((string)a["text"]); return "ok";
                case "goto": agent.Goto(Vec(a["pos"])); return "ok";
                case "saves": return ContraptionSerialiser.GetAllContraptions().Select(m => m.DisplayName ?? m.Name).ToArray();
                case "save": return Save(a);
                case "load": return Load(agent, a);
                case "maps": return new { current = MapName(), maps = MapRegistry.GetAllMaps().Select(m => m.name).ToArray() };
                case "load_map": return LoadMap(a);
                case "time": return TimeControl(a);
                default: throw new Exception("Неизвестная команда: " + cmd);
            }
        }

        // ---------- утилиты ----------

        static float R(float f) => (float)Math.Round(f, 2);
        static float[] V(Vector2 v) => new[] { R(v.x), R(v.y) };
        static Vector2 Vec(JToken t) => t == null ? throw new Exception("Нужна позиция [x, y]") : new Vector2((float)t[0], (float)t[1]);
        static int Id(Object o) => o.GetInstanceID();
        static bool Has(JObject a, string key) => a[key] != null && a[key].Type != JTokenType.Null;
        static string MapName() => MapLoaderBehaviour.CurrentMap ? MapLoaderBehaviour.CurrentMap.name : null;

        static IEnumerable<PhysicalBehaviour> Bodies() => Global.main.PhysicalObjectsInWorld.Where(p => p);

        static Vector2 Center(IEnumerable<Component> parts)
        {
            var list = parts.Select(p => (Vector2)p.transform.position).ToList();
            return list.Count == 0 ? Vector2.zero : list.Aggregate((s, v) => s + v) / list.Count;
        }

        static Bounds BoundsOf(IEnumerable<PhysicalBehaviour> parts)
        {
            var colliders = parts.SelectMany(p => p.GetComponents<Collider2D>()).ToArray();
            if (colliders.Length == 0) return default;
            var b = colliders[0].bounds;
            foreach (var c in colliders) b.Encapsulate(c.bounds);
            return b;
        }

        // id может указывать на отдельное тело (конечность, деталь) или на корень (весь человек/предмет)
        static GameObject Root(JToken id)
        {
            int i = (int)id;
            foreach (var p in Bodies())
                if (Id(p.gameObject) == i || Id(p.transform.root.gameObject) == i) return p.transform.root.gameObject;
            throw new Exception($"Объект {i} не найден, обнови id через scene");
        }

        static PhysicalBehaviour Body(JToken id)
        {
            var exact = Bodies().FirstOrDefault(p => Id(p.gameObject) == (int)id);
            return exact != null ? exact : Root(id).GetComponentInChildren<PhysicalBehaviour>();
        }

        static PhysicalBehaviour[] BodiesOf(JToken id)
        {
            var exact = Bodies().FirstOrDefault(p => Id(p.gameObject) == (int)id);
            return exact != null ? new[] { exact } : Root(id).GetComponentsInChildren<PhysicalBehaviour>();
        }

        static GameObject[] SpawnedRoots() => Bodies().Select(p => p.transform.root.gameObject)
            .Where(r => r.GetComponent<SerialiseInstructions>() != null).Distinct().ToArray();

        static void Remove(GameObject root)
        {
            root.SendMessage("OnUserDelete", SendMessageOptions.DontRequireReceiver);
            Object.Destroy(root);
        }

        static object Brief(GameObject go)
        {
            var parts = go.GetComponentsInChildren<PhysicalBehaviour>();
            return new
            {
                id = Id(go), name = go.name, pos = V(Center(parts)),
                parts = parts.Length > 1 ? parts.Select(p => new { id = Id(p.gameObject), name = p.name }).ToArray() : null
            };
        }

        // ---------- восприятие ----------

        static object Scene(JObject a)
        {
            bool detail = (bool?)a["detail"] ?? false;
            var area = Has(a, "area") ? a["area"].ToObject<float[]>() : null;
            bool Inside(Vector2 p) => area == null || (p.x >= area[0] && p.y >= area[1] && p.x <= area[2] && p.y <= area[3]);

            var objects = new List<object>();
            var people = new List<object>();
            foreach (var group in Bodies().GroupBy(p => p.transform.root.gameObject))
            {
                var parts = group.ToArray();
                var pos = Center(parts);
                if (!Inside(pos)) continue;
                var person = group.Key.GetComponentInChildren<PersonBehaviour>();
                if (person) people.Add(Person(person, pos, detail));
                else objects.Add(Thing(group.Key, parts, pos, detail));
            }
            var wires = Object.FindObjectsOfType<WireBehaviour>().Select(WireInfo).Where(w => w != null && Inside(w.Item1)).Select(w => w.Item2).ToArray();

            var cam = Global.main.camera;
            float h = cam.orthographicSize * 2;
            return new
            {
                map = MapName(), paused = Global.main.Paused, slowMotion = Global.main.SlowMotion,
                view = new { center = V(cam.transform.position), width = R(h * cam.aspect), height = R(h) },
                groundY = Ground(cam.transform.position.x, null),
                objects, people, wires
            };
        }

        static object Thing(GameObject root, PhysicalBehaviour[] parts, Vector2 pos, bool detail)
        {
            var main = parts[0];
            return new
            {
                id = Id(root), name = root.name, pos = V(pos), rot = R(root.transform.eulerAngles.z),
                size = V(BoundsOf(parts).size),
                vel = main.rigidbody ? V(main.rigidbody.velocity) : null,
                temp = R(main.Temperature),
                charge = R(parts.Max(p => p.Charge)),
                conducts = parts.Any(p => p.Properties && p.Properties.Conducting) ? true : (bool?)null,
                fire = parts.Any(p => p.OnFire) ? true : (bool?)null,
                frozen = parts.Any(p => p.GetComponent<FreezeBehaviour>() != null) ? true : (bool?)null,
                parts = detail && parts.Length > 1 ? parts.Select(p => new { id = Id(p.gameObject), name = p.name, pos = V(p.transform.position) }).ToArray() : null
            };
        }

        static object Person(PersonBehaviour p, Vector2 pos, bool detail)
        {
            var limbs = p.Limbs.Where(l => l).Select(l => new
            {
                id = Id(l.gameObject), name = l.name,
                health = R(l.InitialHealth > 0 ? l.Health / l.InitialHealth : 0),
                dismembered = l.IsDismembered,
                fire = l.PhysicalBehaviour && l.PhysicalBehaviour.OnFire
            }).ToArray();
            return new
            {
                id = Id(p.transform.root.gameObject), name = p.transform.root.name, pos = V(pos),
                alive = p.IsAlive(), consciousness = R(p.Consciousness), pain = R(p.PainLevel), shock = R(p.ShockLevel),
                injured = limbs.Where(l => l.health < 0.6f || l.dismembered).Select(l => l.name).ToArray(),
                limbs = detail ? limbs : null
            };
        }

        static Tuple<Vector2, object> WireInfo(WireBehaviour w)
        {
            var joint = w.untypedJoint ? w.untypedJoint : w.GetComponent<AnchoredJoint2D>();
            if (!joint) return null;
            var other = joint.connectedBody;
            Vector2 from = w.transform.TransformPoint(joint.anchor);
            Vector2 to = other ? (Vector2)other.transform.TransformPoint(joint.connectedAnchor) : joint.connectedAnchor;
            return Tuple.Create(from, (object)new
            {
                id = Id(w), type = w.GetType().Name.Replace("Behaviour", ""),
                a = Id(w.gameObject), b = other ? Id(other.gameObject) : (int?)null,
                from = V(from), to = V(to)
            });
        }

        // Ближайшая статичная поверхность (пол карты) под точкой
        static float? Ground(float x, float? fromY)
        {
            var cam = Global.main.camera;
            float y = fromY ?? cam.transform.position.y + cam.orthographicSize;
            foreach (var hit in Physics2D.RaycastAll(new Vector2(x, y), Vector2.down, 5000))
                if (!hit.collider.isTrigger && (!hit.rigidbody || hit.rigidbody.bodyType == RigidbodyType2D.Static)) return R(hit.point.y);
            return null;
        }

        static object Look(JObject a)
        {
            var main = Global.main.camera;
            int width = (int?)a["width"] ?? 1280;
            if (!Has(a, "center") && !Has(a, "size"))
                return (Func<object>)(() =>
                {
                    var screen = ScreenCapture.CaptureScreenshotAsTexture();
                    var shot = Resize(screen, width, width * screen.height / screen.width);
                    Object.Destroy(screen);
                    return Jpeg(shot, main.transform.position, main.orthographicSize * 2);
                });

            // Отдельная камера: агент смотрит куда хочет и не трогает камеру игрока
            Vector2 center = Has(a, "center") ? Vec(a["center"]) : (Vector2)main.transform.position;
            float size = (float?)a["size"] ?? main.orthographicSize * 2;
            int height = (int?)a["height"] ?? width * 9 / 16;
            var eye = new GameObject("PPGBridge.Eye").AddComponent<Camera>();
            eye.CopyFrom(main);
            eye.transform.position = new Vector3(center.x, center.y, main.transform.position.z);
            eye.orthographicSize = size / 2;
            var rt = RenderTexture.GetTemporary(width, height, 24);
            eye.targetTexture = rt;
            eye.Render();
            var tex = Read(rt);
            RenderTexture.ReleaseTemporary(rt);
            Object.Destroy(eye.gameObject);
            return Jpeg(tex, center, size);
        }

        static Texture2D Resize(Texture src, int w, int h)
        {
            var rt = RenderTexture.GetTemporary(w, h);
            Graphics.Blit(src, rt);
            var tex = Read(rt);
            RenderTexture.ReleaseTemporary(rt);
            return tex;
        }

        static Texture2D Read(RenderTexture rt)
        {
            var prev = RenderTexture.active;
            RenderTexture.active = rt;
            var tex = new Texture2D(rt.width, rt.height, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
            tex.Apply();
            RenderTexture.active = prev;
            return tex;
        }

        static object Jpeg(Texture2D tex, Vector2 center, float height)
        {
            var bytes = tex.EncodeToJPG(85);
            float width = height * tex.width / tex.height;
            Object.Destroy(tex);
            return new { jpeg = Convert.ToBase64String(bytes), center = V(center), width = R(width), height = R(height) };
        }

        static SpawnableAsset[] Items() => CatalogBehaviour.Main.Catalog.Items.Where(i => i).ToArray();

        static object Catalog(JObject a)
        {
            string q = (string)a["query"] ?? "", cat = (string)a["category"] ?? "";
            var found = Items().Where(i => i.VisibleInCatalog
                && (cat == "" || (i.Category && i.Category.name.IndexOf(cat, NoCase) >= 0))
                && (q == "" || i.name.IndexOf(q, NoCase) >= 0 || (i.Description ?? "").IndexOf(q, NoCase) >= 0)).ToArray();
            return new
            {
                total = found.Length,
                categories = Items().Where(i => i.Category).Select(i => i.Category.name).Distinct().ToArray(),
                items = found.Take((int?)a["limit"] ?? 60).Select(i => new
                {
                    name = i.name,
                    category = i.Category ? i.Category.name : null,
                    description = (i.Description ?? "").Replace('\n', ' ').Substring(0, Math.Min(160, (i.Description ?? "").Length))
                }).ToArray()
            };
        }

        // ---------- действия ----------

        static object Spawn(Agent agent, JObject a)
        {
            string name = (string)a["item"];
            var asset = ModAPI.FindSpawnable(name) ?? Items().FirstOrDefault(i => string.Equals(i.name, name, NoCase))
                ?? throw new Exception($"Предмет '{name}' не найден, поищи через catalog");
            var pos = Vec(a["pos"]);

            // Повторяет CatalogBehaviour.Spawn из игры, чтобы предмет вёл себя как заспавненный руками
            var go = Object.Instantiate(asset.Prefab, pos, Quaternion.Euler(0, 0, (float?)a["rotation"] ?? 0));
            go.AddComponent<DeregisterBehaviour>();
            if ((bool?)a["flipped"] == true) go.transform.localScale = Vector3.Scale(go.transform.localScale, new Vector3(-1, 1, 1));
            go.AddComponent<TexturePackApplier>();
            go.AddComponent<AudioSourceTimeScaleBehaviour>();
            go.AddComponent<SerialiseInstructions>().OriginalSpawnableAsset = asset;
            go.name = asset.name;
            CatalogBehaviour.SpawnedGameObjects.Add(go);
            UndoControllerBehaviour.RegisterAction(new ObjectCreationAction(go));

            if ((bool?)a["frozen"] == true) Freeze(go.GetComponentsInChildren<PhysicalBehaviour>(), true);
            agent.Act(pos, asset.name);
            return Brief(go);
        }

        static object Delete(Agent agent, JObject a)
        {
            var removed = new List<int>();
            foreach (var t in a["ids"] ?? new JArray())
            {
                int i = (int)t;
                var wire = Object.FindObjectsOfType<WireBehaviour>().FirstOrDefault(w => Id(w) == i);
                if (wire)
                {
                    wire.OnUserDelete();
                    Object.Destroy(wire);
                }
                else
                {
                    var root = Root(t);
                    agent.Act(root.transform.position, "delete " + root.name);
                    Remove(root);
                }
                removed.Add(i);
            }
            return new { removed };
        }

        static object Clear()
        {
            var roots = SpawnedRoots();
            foreach (var r in roots) Remove(r);
            return new { removed = roots.Length };
        }

        static object Move(Agent agent, JObject a)
        {
            var root = Root(a["id"]);
            var to = Vec(a["pos"]);
            root.transform.position += (Vector3)(to - Center(root.GetComponentsInChildren<PhysicalBehaviour>()));
            if (Has(a, "rotation")) root.transform.rotation = Quaternion.Euler(0, 0, (float)a["rotation"]);
            foreach (var rb in root.GetComponentsInChildren<Rigidbody2D>())
            {
                rb.velocity = Vector2.zero;
                rb.angularVelocity = 0;
            }
            Physics2D.SyncTransforms();
            agent.Act(to, "move " + root.name);
            return Brief(root);
        }

        static object Set(Agent agent, JObject a)
        {
            var bodies = BodiesOf(a["id"]);
            foreach (var p in bodies)
            {
                if (Has(a, "fire")) { if ((bool)a["fire"]) p.Ignite(); else p.Extinguish(); }
                if (Has(a, "temperature")) p.Temperature = (float)a["temperature"];
                if (Has(a, "charge")) p.Charge = (float)a["charge"];
                if (Has(a, "velocity") && p.rigidbody) p.rigidbody.velocity = Vec(a["velocity"]);
            }
            if (Has(a, "frozen")) Freeze(bodies, (bool)a["frozen"]);
            agent.Act(bodies[0].transform.position, "set " + bodies[0].name);
            return "ok";
        }

        static void Freeze(IEnumerable<PhysicalBehaviour> bodies, bool on)
        {
            foreach (var p in bodies)
            {
                var f = p.GetComponent<FreezeBehaviour>();
                if (on && !f)
                {
                    p.gameObject.AddComponent<FreezeBehaviour>();
                    p.gameObject.BroadcastMessage("OnUserFreeze", SendMessageOptions.DontRequireReceiver);
                }
                else if (!on && f)
                {
                    Object.Destroy(f);
                    p.gameObject.BroadcastMessage("OnUserUnfreeze", SendMessageOptions.DontRequireReceiver);
                }
            }
        }

        // То же, что пункт «Activate» в контекстном меню игры
        static object Activate(Agent agent, JObject a)
        {
            var p = Body(a["id"]);
            p.BroadcastMessage("Use", new ActivationPropagation(true, 0, p.gameObject), SendMessageOptions.DontRequireReceiver);
            agent.Act(p.transform.position, "use " + p.name);
            return "ok";
        }

        // Создаёт сустав так же, как инструмент игры при протягивании мышью, и вызывает его OnJointCreate
        static object Wire(Agent agent, JObject a)
        {
            string kind = (string)a["type"] ?? "copper";
            var type = typeof(ToolBehaviour).Assembly.GetType(WireTools.TryGetValue(kind, out var cls) ? cls : kind)
                ?? throw new Exception($"Неизвестный тип связи '{kind}'. Доступны: {string.Join(", ", WireTools.Keys)}");
            var A = Body(a["a"]);
            var B = Has(a, "b") ? Body(a["b"]) : null;
            Vector2 from = Has(a, "from") ? Vec(a["from"]) : (Vector2)A.transform.position;
            Vector2 to = Has(a, "to") ? Vec(a["to"]) : B ? (Vector2)B.transform.position : throw new Exception("Без b нужна точка 'to' (крепление к фону)");

            AnchoredJoint2D joint;
            if (typeof(FixedWireTool).IsAssignableFrom(type)) joint = A.gameObject.AddComponent<FixedJoint2D>();
            else if (typeof(SpringJointWireTool).IsAssignableFrom(type)) joint = A.gameObject.AddComponent<SpringJoint2D>();
            else if (typeof(DistanceWireTool).IsAssignableFrom(type))
            {
                var d = A.gameObject.AddComponent<DistanceJoint2D>();
                d.maxDistanceOnly = true;
                joint = d;
            }
            else throw new Exception(type.Name + " не является инструментом связи");

            bool isFixed = joint is FixedJoint2D;
            joint.autoConfigureConnectedAnchor = isFixed;
            joint.anchor = A.transform.InverseTransformPoint(from);
            if (B) joint.connectedBody = B.rigidbody;
            if (!B || !isFixed) joint.connectedAnchor = B ? (Vector2)B.transform.InverseTransformPoint(to) : to;
            joint.enableCollision = true;

            var host = new GameObject("PPGBridge.Tool");
            try
            {
                var tool = host.AddComponent(type);
                var args = isFixed ? new object[] { joint, to } : new object[] { joint };
                type.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                    .First(m => m.Name == "OnJointCreate" && m.GetParameters().Length == args.Length)
                    .Invoke(tool, args);
            }
            finally { Object.Destroy(host); }

            agent.Act(from, kind);
            var wire = A.GetComponents<WireBehaviour>().LastOrDefault();
            return new { id = wire ? Id(wire) : 0, type = type.Name, a = Id(A.gameObject), b = B ? Id(B.gameObject) : (int?)null };
        }

        // ---------- сохранения и карты ----------

        static object Save(JObject a)
        {
            string name = (string)a["name"] ?? throw new Exception("Нужно имя name");
            var roots = Has(a, "ids") ? a["ids"].Select(Root).Distinct().ToArray() : SpawnedRoots();
            if (roots.Length == 0) throw new Exception("Нечего сохранять");
            var center = Center(roots.SelectMany(r => r.GetComponentsInChildren<PhysicalBehaviour>()));
            ContraptionSerialiser.SaveContraption(name, ObjectStateConverter.Convert(roots, center));
            return new { saved = name, objects = roots.Length, center = V(center) };
        }

        static object Load(Agent agent, JObject a)
        {
            string name = (string)a["name"];
            var meta = ContraptionSerialiser.GetAllContraptions().FirstOrDefault(m => string.Equals(m.Name, name, NoCase) || string.Equals(m.DisplayName, name, NoCase))
                ?? throw new Exception($"Сохранение '{name}' не найдено, смотри saves");
            var pos = Has(a, "pos") ? Vec(a["pos"]) : (Vector2)Global.main.camera.transform.position;
            var objects = ObjectStateConverter.Convert(ContraptionSerialiser.LoadContraption(meta).ObjectStates, pos, (bool?)a["flipped"] ?? false);
            UndoControllerBehaviour.RegisterAction(new PasteLoadAction(objects, meta.DisplayName));
            agent.Act(pos, "load " + meta.DisplayName);
            return new { loaded = meta.DisplayName, objects = objects.Where(o => o && o.transform.parent == null).Select(Brief).ToArray() };
        }

        static object LoadMap(JObject a)
        {
            string name = (string)a["name"];
            var map = MapRegistry.GetAllMaps().FirstOrDefault(m => string.Equals(m.name, name, NoCase) || m.UniqueIdentity == name)
                ?? throw new Exception($"Карта '{name}' не найдена, смотри maps");
            MapLoaderBehaviour.CurrentMap = map;
            SceneManager.LoadScene(SceneManager.GetActiveScene().buildIndex);
            return new { loading = map.name, note = "Сцена перезагружается, все объекты удалены" };
        }

        static object TimeControl(JObject a)
        {
            if (Has(a, "paused") && (bool)a["paused"] != Global.main.Paused) Global.main.TogglePaused();
            if (Has(a, "slowMotion") && (bool)a["slowMotion"] != Global.main.SlowMotion) Global.main.ToggleSlowmotion();
            return new { paused = Global.main.Paused, slowMotion = Global.main.SlowMotion };
        }
    }
}
