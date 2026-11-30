# PPG MCP — ИИ-агент как отдельный игрок в People Playground

Мод подключает любого ИИ-агента с поддержкой MCP (Claude Code, Codex, Claude Desktop, Cursor и другие)
к People Playground. Агент видит карту текстом и картинкой, спавнит предметы, тянет провода и тросы,
включает устройства, сохраняет и загружает постройки, переключает карты. В игре он появляется
цветным квадратом со своим именем сверху и подлетает к месту, где что-то делает.
Курсор и камеру игрока он не трогает.

```
Агент (Claude, Codex…) ──stdio── MCP-сервер (server/, Node.js) ──TCP 127.0.0.1:7777── плагин PPGBridge (plugin/, внутри игры)
```

## ⚠️ Сначала прочитай про версию игры

С обновления 1.28 (27 октября 2026) People Playground официально не запускает C#-моды: после двух волн
вредоносных модов в Workshop разработчик отключил старую систему. Новая система на Lua обещана,
но на конец ноября 2026 её ещё нет, и её API неизвестен.

Поэтому плагин сделан под **BepInEx 5**, сторонний загрузчик для Unity-игр. Под 1.28 через него уже
работают другие моды. Разработчик предупреждает, что сторонние загрузчики опасны. Опасность в чужом
коде, который ты запускаешь. Здесь весь код открыт, собираешь его сам. Не ставь вместе с ним
непроверенные чужие DLL.

Когда выйдет официальный Lua-API, переписать придётся только `plugin/`. MCP-сервер и протокол останутся.

## Установка

### 1. BepInEx 5

1. Скачай **BepInEx 5.4.23.x для Windows x64** со страницы релизов: https://github.com/BepInEx/BepInEx/releases
2. Распакуй содержимое архива в папку игры (где лежит `People Playground.exe`).
3. Запусти игру один раз и закрой. Появится папка `BepInEx/plugins`.

### 2. Плагин PPGBridge

**Вариант А, собрать самому (рекомендую).** Нужен .NET SDK 8: https://dotnet.microsoft.com/download

```bash
cd plugin
dotnet build -c Release -p:PPG="C:\Program Files (x86)\Steam\steamapps\common\People Playground"
```

Сборка идёт против настоящих DLL твоей игры и сама кладёт `PPGBridge.dll` в `BepInEx/plugins/PPGBridge/`.
Если путь к игре стандартный, `-p:PPG=...` можно не писать.

**Вариант Б, готовая DLL.** Скопируй `plugin/prebuilt/PPGBridge.dll` в `BepInEx/plugins/PPGBridge/`.
Она собрана против сигнатур игры, а не против самой игры (см. «Что проверено»). Если какая-то команда
падает с `MissingMethodException`, собери плагин сам.

Запусти игру. В `BepInEx/LogOutput.log` должна быть строка `PPG MCP Bridge 0.1.0 слушает 127.0.0.1:7777`.
Порт меняется в `BepInEx/config/ppg.mcp.bridge.cfg`.

### Linux (нативная версия игры)

С 1.28 у игры есть нативная Linux-версия, мод на ней работает. Отличия от Windows:

1. Скачай BepInEx **linux_x64** (не win_x64) и распакуй прямо в папку игры, рядом с `People Playground.x86_64`:

   ```bash
   unzip ~/Downloads/BepInEx_linux_x64_5.4.23*.zip -d "$HOME/.local/share/Steam/steamapps/common/People Playground"
   ```

2. Разреши запуск скрипта и пропиши его в Steam:

   ```bash
   chmod +x "$HOME/.local/share/Steam/steamapps/common/People Playground/run_bepinex.sh"
   ```

   Steam → People Playground → Свойства → Параметры запуска: `./run_bepinex.sh %command%`.
   Без этого скрипт ругается `Please set executable_name to a valid name`. Proton в свойствах игры должен быть выключен.

3. Плагин: готовая DLL подходит и для Linux.

   ```bash
   mkdir -p "$HOME/.local/share/Steam/steamapps/common/People Playground/BepInEx/plugins/PPGBridge"
   curl -L -o "$HOME/.local/share/Steam/steamapps/common/People Playground/BepInEx/plugins/PPGBridge/PPGBridge.dll" https://github.com/RBXLU/people-playground-mcp/raw/main/plugin/prebuilt/PPGBridge.dll
   ```

   Или собери сам, указав путь к игре: `dotnet build plugin -c Release -p:PPG="$HOME/.local/share/Steam/steamapps/common/People Playground"`.

4. В пути есть пробел. В fish пиши путь в кавычках через `$HOME` (внутри кавычек `~` не раскрывается) или экранируй пробел: `People\ Playground`.

### 3. MCP-сервер

Нужен Node.js 18 или новее: https://nodejs.org

```bash
cd server
npm install
```

### 4. Подключение к агенту

Подставь свой путь к `server/index.js`.

**Claude Code:**

```bash
claude mcp add ppg -- node "C:/mods/people-playground-mcp/server/index.js"
```

**Codex CLI:**

```bash
codex mcp add ppg -- node "C:/mods/people-playground-mcp/server/index.js"
```

или вручную в `~/.codex/config.toml`:

```toml
[mcp_servers.ppg]
command = "node"
args = ["C:/mods/people-playground-mcp/server/index.js"]
```

**Claude Desktop, Cursor и другие с JSON-конфигом:**

```json
{
  "mcpServers": {
    "ppg": { "command": "node", "args": ["C:/mods/people-playground-mcp/server/index.js"] }
  }
}
```

Имя над аватаром определяется само по клиенту: Claude, Codex, Cursor, Gemini, Copilot, Cline.
Своё имя и цвет задаются переменными окружения:

| Переменная | Зачем |
|---|---|
| `PPG_AGENT_NAME` | имя над аватаром |
| `PPG_AGENT_COLOR` | цвет аватара, например `#ff8800` |
| `PPG_PORT` / `PPG_HOST` | если поменял порт плагина |
| `BRAVE_API_KEY` | ключ Brave Search API для `web_search`; без него агент ищет своим встроенным поиском |

Можно подключить несколько агентов сразу: у каждого будет свой аватар.

## Что умеет агент

| Инструмент | Что делает |
|---|---|
| `guide` | шпаргалка по механикам: координаты, постройки, электричество, сигналы. Агент читает её первой |
| `game_state` | текстом: карта, что видит игрок, высота пола, объекты (id, позиция, размер, заряд, проводимость, температура, огонь, заморозка), люди (жив, сознание, травмы), провода |
| `look` | картинка: ровно то, что на экране, или любая область отдельной камерой |
| `catalog` | поиск предметов: точные названия, категории, описания |
| `spawn` | заспавнить предмет |
| `build` | много команд за один вызов со ссылками `$имя` и `$имя.Head` на только что созданное |
| `connect` | провода и связи: медный провод (ток), трос, кабель, цепь, пружины, жёсткие крепления, сигнальные провода, капельница, бинт; крепление к фону |
| `activate` | «использовать» предмет, как пункт Activate в игре |
| `set_state` | заморозить, поджечь, температура, заряд, скорость |
| `move`, `delete`, `clear` | переместить, удалить, очистить песочницу (карта остаётся) |
| `say` | реплика в облачке над аватаром |
| `contraptions` | сохранить постройку в Contraptions игры (появится у тебя в каталоге) и загрузить обратно |
| `maps` | список карт и переключение |
| `time` | пауза и замедление |
| `ground` | высота пола в точке |
| `raw` | любая команда протокола напрямую (JSON) |
| `release_notes` | свежие патчноуты People Playground из Steam |
| `web_search`, `fetch_url` | поиск (по ключу Brave) и чтение страниц, например фан-вики |

Примеры просьб агенту:

- «Посмотри, что сейчас на карте, и опиши»
- «Построй мост из досок между двумя замороженными бетонными плитами и проверь, что он держится»
- «Собери цепь: генератор, медный провод, три лампочки. Включи и покажи скриншот»
- «Поставь человека на кнопку так, чтобы через сигнальный провод включилась сирена»
- «Сохрани постройку как bridge_v1, очисти карту и загрузи её левее»

## Протокол (для своих скриптов)

Плагин слушает TCP `127.0.0.1:7777`. Одна строка JSON на запрос и одна на ответ:

```
→ {"id":1,"cmd":"spawn","args":{"item":"Brick","pos":[0,2]}}
← {"id":1,"ok":true,"result":{"id":-12345,"name":"Brick","pos":[0,2]}}
← {"id":2,"ok":false,"error":"Предмет 'Brik' не найден, поищи через catalog"}
```

Позиции в мировых единицах `[x, y]`, ось y вверх, углы в градусах.

| cmd | args |
|---|---|
| `hello` | `name`, `color` — представиться (создаёт аватар) |
| `ping` | — |
| `scene` | `area?: [minX,minY,maxX,maxY]`, `detail?` |
| `look` | `center?`, `size?`, `width?`, `height?` — без аргументов снимает экран |
| `catalog` | `query?`, `category?`, `limit?` |
| `ground` | `x`, `y?` |
| `spawn` | `item`, `pos`, `rotation?`, `flipped?`, `frozen?` |
| `wire` | `a`, `b?`, `type?`, `from?`, `to?` |
| `move` | `id`, `pos`, `rotation?` |
| `set` | `id`, `frozen?`, `fire?`, `temperature?`, `charge?`, `velocity?` |
| `activate` | `id` |
| `delete` | `ids` |
| `clear` | — |
| `say` / `goto` | `text` / `pos` |
| `saves` / `save` / `load` | — / `name`, `ids?` / `name`, `pos?`, `flipped?` |
| `maps` / `load_map` | — / `name` |
| `time` | `paused?`, `slowMotion?` |

## Что проверено, а что нет

**Проверено в живой игре** (1.28, нативный Linux, Claude Code): плагин грузится, аватар появляется,
агент спавнит предметы и строит дом из стен, балок, окон и мебели со связями `wooden_binding`.

Найдено и исправлено: в 1.28 `ContraptionSerialiser.SaveContraption` возвращает `ContraptionMetaData`
вместо `void`, поэтому старая готовая DLL падала на сохранении. Если у тебя DLL до этого исправления,
скачай её заново или собери плагин сам.

Как плагин писался до проверки:

- Плагин написан по официальному справочнику API (wiki.studiominus.nl) и декомпилированному коду игры 1.27.5.
  Спавн, провода, удаление, активация и заморозка повторяют код самой игры. Изменения API в 1.28
  сверены по загрузчику deSwitcher, который совместим с 1.28.
- Плагин компилируется без ошибок и предупреждений против заглушек с этими сигнатурами
  и Unity reference-сборок.
- MCP-сервер прогнан настоящим MCP-клиентом против имитации плагина: список из 21 инструмента,
  состояние, скриншот, пакетная сборка со ссылками, ошибки, обрыв и повторное подключение,
  Steam-новости, загрузка страниц.

Если `dotnet build` ругается на какой-то класс или метод, значит в 1.28 его переименовали.
Пришли текст ошибки, поправлю.

Известные ограничения:

- `look` с `center`/`size` рисует отдельной камерой. Освещение и фон там могут отличаться от экрана.
  `look` без аргументов снимает ровно экран.
- Сохранения агента попадают в каталог без миниатюры.
- id объектов живут до перезагрузки сцены. После `maps load` и загрузки сохранений нужно заново вызвать `game_state`.
- Плагин слушает только 127.0.0.1. Любая программа на твоём компьютере может управлять песочницей
  через этот порт, к файлам доступа у неё нет.

## Структура

```
plugin/
  PPGBridge.csproj     сборка против DLL игры, автокопирование в BepInEx/plugins
  src/Plugin.cs        TCP-сервер и очередь в главный поток Unity
  src/Commands.cs      команды: сцена, скриншоты, спавн, провода, сохранения, карты
  src/Agents.cs        аватар агента: квадрат, имя, облачко речи
  prebuilt/            готовая DLL
server/
  index.js             MCP-сервер
  guide.md             шпаргалка по механикам игры для агента
```
