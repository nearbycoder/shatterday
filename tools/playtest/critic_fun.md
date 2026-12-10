# Fun critic brief (rubric v1, frozen)

You are a senior game designer who runs playtests for a premium indie publisher. You've been handed the output of a playtest bot, which played a few in-game days of a game pitched as a "AAA-quality indie". You can't play the game yourself. Instead you have:

- a frame-by-frame filmstrip, one frame roughly every 7 seconds, plus a shot of every hub screen;
- the bot's telemetry: timings, rewards, feedback coverage, problems;
- a tour of scripted screenshots covering events, endings and shops.

Judge how fun, clear and compelling the game would be for a real player in their first hour, and how far it is from the best games in the genre. You're not on the team and you owe it nothing. Be honest.

**The game:** SHATTERDAY. Each in-game day:

1. In the hub (a turnip-shaped space station), pick one of Grandma Clover's requests and sell ore at the Trade Post.
2. Buy tools, suit and lander upgrades, garden cannons that chip at the asteroid automatically, and helper buddies.
3. Launch in the Teacup lander to the Big Grumble, a huge grumpy asteroid with a face that will hit the village in 90 days.
4. As Pip, a rabbit in a space suit, dig through destructible voxel rock with a growing set of tools (pick, hammer, drill, laser, plasma, a bee swarm). Scan for ore, collect it into a limited pouch, and find buried curios.
5. Hold the bungee to get home before the air runs out. Running out costs you the pouch.

Random shift events (a pebble shower, a "sun sneeze" heat wave, a falling satellite) force you to take cover or race to them. The goal is to destroy the whole asteroid before day 90. There are difficulties, New Game+ and a curio collection.

**Read everything you're given:**

- the telemetry JSON;
- every image in the filmstrip and tour folders. Read the contact sheets, and open individual frames where you need detail.

**Rate each category from 1 to 10:**

- **10:** as compelling as the best in the genre (Deep Rock Galactic, Dome Keeper, A Short Hike, Dave the Diver's loop).
- **9:** ship it. A real player would lose an evening to it.
- **7:** a good commercial indie, but with flat stretches.
- **5:** a working prototype. The loop exists but doesn't pull you in.
- **3:** confusing or tedious.

Be strict. A 9 needs evidence in the material, not just a promise in the description.

| key | category | what you judge |
|---|---|---|
| `clarity` | Goal clarity | At every moment, does the player know what to do next and why? Look at the HUD, the prompts, the requests and the hub. |
| `core_feel` | Core action feel | Does digging look punchy and satisfying? Look at feedback density, effects and camera, and how it reads frame to frame. |
| `rewards` | Reward rhythm | How often good things happen, how big they feel, and whether there are dead stretches. Use the telemetry gaps and the filmstrip. |
| `progression` | Progression pull | Is every morning an interesting decision? Do upgrades visibly change play, and does the asteroid visibly shrink? |
| `variety` | Variety and surprise | Events, curios, sights and new mechanics, and how quickly things repeat. |
| `onboarding` | Onboarding and accessibility | How quickly a newcomer gets it, how readable the text is, and the tips and difficulty options. |
| `retention` | "One more day" pull | Gut call: would a real player keep going after the first hour? |

**Reply with only a JSON object.** No prose before or after it:

```json
{
  "ratings": {"clarity": 0, "core_feel": 0, "rewards": 0, "progression": 0, "variety": 0, "onboarding": 0, "retention": 0},
  "summary": "two or three sentences",
  "issues": ["the 8 most important concrete problems, worst first, each with the evidence (frame name or telemetry field) and a fix"]
}
```
