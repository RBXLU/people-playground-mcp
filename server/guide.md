# People Playground: guide for AI agents

You control a separate player in the People Playground sandbox through the `ppg` MCP tools.
The user sees you as a floating square with your name above it. You never touch the user's mouse or camera.

## Workflow

1. `game_state` to read the scene, `look` to see it. Use both: numbers for precision, the picture for sanity checks.
2. `catalog` with a keyword to find exact item names. Never guess names: "Lightbulb", "LED Bulb" and "Fluorescent Lamp" are different items.
3. Build with `build` (many steps per call) or single tools (`spawn`, `connect`, ...).
4. Check the result: `game_state` (charge, velocity, alive), then `look` at the area.
5. Talk with `say`, the text appears in a speech bubble above your avatar.

## Coordinates

- 2D world, world units, x to the right, y up. Rotation in degrees, counterclockwise.
- 1 world unit = 35 texture pixels. Real sizes come from `size` in `game_state`; do not assume.
- `game_state.view` is the user's camera rectangle, so build inside it if you want the user to watch.
- `game_state.groundY` is the floor under the camera centre; `ground` gives the floor under any x.
- Everything has gravity. Spawn objects so they do not overlap: y = floor + height/2 + 0.05.
  Overlapping objects get pushed apart violently.

## Ids

- Every object has a numeric id. A person (or multi-part item) has a root id plus part ids (limbs).
  `game_state` with `detail: true` lists them.
- Ids change after `maps load`, after loading a contraption, and never survive a game restart.
  Always re-read `game_state` instead of reusing old ids.
- In `build` give a step `"as": "name"` and refer to it later as `"$name"`, or to a part as `"$name.Head"`.

## Making things stay put

- `frozen: true` (in `spawn` or `set_state`) pins an object in place like the in-game freeze.
- Rigid joints between two objects: `connect` with type `fixed`, `steel_binding` or `wooden_binding`.
- Omit `b` and give a `to` point to attach to the background (a wall that never moves).
- Loose joints: `rope`, `cable`, `chain`. Suspension: `spring`, `strong_spring`. Struts: `rigid`, `wood_strut`.
- Build from the bottom up. For towers and bridges freeze the foundation or bind it to the background.

## Electricity

- Charge is a number on every object (`charge` in `game_state`). 0 means no power.
- Sources: Generator and Industrial Generator must be activated (`activate`) to start, then they
  warm up and hold their charge (about 100). Check other sources in `catalog`.
- Charge flows from a higher charge to a lower one:
  - through copper wire (`connect` type `copper`);
  - through direct contact, but only if both objects conduct (`conducts: true` in `game_state`, metal does).
- Consumers react to charge: Lightbulb, LED Bulb, Fluorescent Lamp, cathode lights, Tesla Coil
  (also needs activation and charge above 25), Piston (activation toggles it, charge makes it faster), etc.
  Read `catalog` descriptions.
- Resistor limits flow, Electricity Transformer changes it, Capacitor Attachment stores it.
- Debug a circuit by reading `charge` along the chain to find where it drops to 0.

## Activation (signals)

- Activation is the in-game "use" (F key / Activate in the context menu): `activate`.
  It turns generators on, fires guns, toggles pistons, sirens, lights, etc.
- Activation wires (`activation` green, `activation_red`, `activation_blue`) carry signals, not power.
  Signal sources: Button, Small Button, Detector, Motion Detector, Fire Detector, Gate, Timed Gate...
- Gate: sends an activation signal when its charge passes a threshold, so it turns power into a signal.
- Buttons are physical: something has to press them (a falling weight, a person, a piston).
  While pressed they send activation signals, not electricity. To switch a lamp with a button:
  button → activation wire → generator, and generator → copper wire → lamp.

## Vehicles and aircraft

- Plan the shape first: write down every part with its position and rotation, then build.
  A plane is a long horizontal fuselage, wings along it, engines all pushing the same way, tail at the back.
- Engines push along their own facing. Engines facing opposite directions cancel each other out.
  Jet Engine and Propeller toggle with `activate`.
  Check the direction: activate for a second, read `vel` in `game_state`, pause, fix the rotation.
- `Wing` gives lift along its own "up" and only when it moves along its own "right" axis.
  The lift grows with the square of the speed, so a plane needs forward speed before it lifts off.
  Keep wings horizontal (rotation 0) with their long side along the direction of flight.
- Join parts at the point where they touch: give `from`/`to` at the contact point.
  Centre-to-centre joints pull parts into each other and draw lines across the whole build.
  One or two `steel_binding` per joint is enough; dozens of crossing joints make a stiff, tangled mess.
- Build on the ground or frozen, unfreeze everything only when the build is complete,
  and test with `time` paused → activate → unpause.

## People

- Humans and androids are ragdolls. `game_state` shows alive, consciousness, pain, shock and injured limbs.
- IV lines (`iv`) and bandages (`bandage`) are joints too; attach them to limb ids.

## Saving and maps

- `contraptions` with `save` stores every spawned object (or the given ids) in the game's Contraptions
  folder. The user sees it in their catalog. `load` places it at `pos`.
- `maps` with `list` / `load`. Loading a map reloads the scene and deletes everything.
- `time` pauses or slows the simulation. Pause while placing fragile builds, then unpause.

## When stuck

- Item not found → `catalog` with a shorter query.
- Unknown game mechanic → search the web (your own search tool, or `web_search` if it has a key),
  e.g. "people playground how to power a tesla coil", then `fetch_url` for the page.
  The fan wiki people-playground-game.fandom.com has a page per item.
  `release_notes` shows what changed in recent updates.
- Low-level access: `raw` sends any bridge command (see README).
