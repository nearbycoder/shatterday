"""SHATTERDAY audio spec: every music cue, SFX and VO line generated with ElevenLabs.

Edit here, then run gen_music.py / gen_sfx.py / gen_vo.py (they skip assets whose raw
file already exists), then process.py to trim/normalise/loop and write the manifest.
"""

STYLE = ("cozy sci-fi cartoon game score, playful toy-like synths, light orchestra, "
         "warm and family-friendly, never aggressive, no vocals")

# id, seconds, loop, bpm, mood, prompt
MUSIC = [
    dict(id="title_theme", secs=90, loop=True, bpm=100, mood="wonder, hopeful, playful",
         prompt="Title screen theme for a cozy space mining game about a tiny garden planet and a grumpy talking asteroid. "
                "Memorable whistle-able melody on glockenspiel and soft analog toy synth lead, warm pizzicato strings, "
                "light orchestral strings swelling gently, soft brushed drums, bouncy bass, sense of wonder and adventure. "
                "100 BPM, major key."),
    dict(id="turnip_morning", secs=120, loop=True, bpm=92, mood="calm, cozy, morning",
         prompt="Calm cozy morning hub music aboard a turnip-shaped space station. Gentle ukulele strumming, soft marimba melody, "
                "warm pad synth, light shaker, a sleepy sunrise feeling with a cup of tea. Relaxed, homely, content. "
                "92 BPM, major key. Seamless loop, no intro, no ending, no fade out."),
    dict(id="dig_calm", secs=120, loop=True, bpm=96, mood="calm, curious, exploring",
         prompt="Relaxed exploration music while digging on a cartoon asteroid. Plucky toy synth arpeggios, soft kalimba, "
                "mellow bass, light brushed percussion, airy space pads, curious and focused but cozy. "
                "96 BPM. Seamless loop, no intro, no ending, no fade out."),
    dict(id="dig_mid", secs=120, loop=True, bpm=112, mood="driving, upbeat, busy",
         prompt="Upbeat busy digging music for a cozy space mining game, more drive and momentum. Bouncy synth bass, "
                "marimba ostinato, toy synth lead melody, pizzicato strings, punchy but soft drum groove, cheerful determination. "
                "112 BPM, major key. Seamless loop, no intro, no ending, no fade out."),
    dict(id="dig_tense", secs=90, loop=True, bpm=128, mood="urgent, hurry, still fun",
         prompt="Playful hurry-up music when air is running low in a family-friendly space mining game. Ticking clock-like "
                "pizzicato strings, quick staccato toy synths, bubbly bass, light snare rolls, cartoon urgency like a "
                "comedic chase, still fun and never scary or aggressive. 128 BPM. Seamless loop, no intro, no ending, no fade out."),
    dict(id="shop_jingle", secs=20, loop=True, bpm=112, mood="cheerful, welcoming, shop",
         prompt="Instrumental 20-second seamless loop shop jingle for a cozy cartoon space game: bouncy marimba, plucky toy synth, "
                "light pizzicato strings, soft shaker, cheerful and welcoming merchant theme, 112 BPM, major key, no vocals, "
                "no intro, no ending, no fade out."),
    dict(id="victory_festival", secs=90, loop=False, bpm=120, mood="joyful, triumphant, festival",
         prompt="Joyful finale music for a flower festival celebration on a tiny garden planet after saving the world. "
                "Festive brass fanfare, bright glockenspiel, ukulele, accordion-like toy synth, light orchestra, hand claps "
                "and tambourine, triumphant and heartwarming, a happy parade. 120 BPM, major key. Ends with a warm final chord."),
    dict(id="impact_sad", secs=45, loop=False, bpm=70, mood="bittersweet, gentle, hopeful",
         prompt="Bittersweet gentle music after a cozy space mission did not succeed. Soft solo piano with music box, "
                "warm cello, gentle string pad, tender and a little sad but hopeful, like a hug and a promise to try again. "
                "70 BPM. Ends softly."),
    dict(id="menu_ambient_space", secs=60, loop=True, bpm=None, mood="ambient, dreamy, space",
         prompt="Dreamy ambient space pad for a pause menu in a cozy cartoon space game. Slow evolving warm synth pads, "
                "soft twinkling chimes like distant stars, gentle low drone, very calm, no drums. "
                "Seamless loop, no intro, no ending, no fade out."),
]

# id, prompt, seconds (None = auto), variants, volume (suggested AudioSource volume), loop
def S(id, prompt, secs=None, variants=1, volume=0.8, loop=False, infl=0.5):
    return dict(id=id, prompt=prompt, secs=secs, variants=variants, volume=volume, loop=loop, infl=infl)

TOY = "cartoon game sound effect, clean, no music, "
SFX = [
    # --- digging tools ---
    S("pick_tap", TOY + "small pickaxe tapping on rock, light crisp stone tick with tiny crumble", 0.5, 3, 0.7),
    S("hammer_thump", TOY + "chunky hammer thump hitting rock, solid satisfying bonk with small debris", 0.6, 3, 0.8),
    S("drill_loop", TOY + "small toy-like electric twirly drill grinding into stone, continuous whirring buzz", 4, 1, 0.6, loop=True),
    S("laser_loop", TOY + "soft sci-fi sunbeam laser beam, continuous warm humming zap with gentle sizzle on rock", 4, 1, 0.6, loop=True),
    S("plasma_loop", TOY + "bubbly plasma whisk tool, continuous swirling electric fizz and warble, sci-fi", 4, 1, 0.6, loop=True),
    S("swarm_launch", TOY + "swarm of tiny robot bumblebees launching, quick buzzing whoosh flying away", 1.0, 3, 0.7),
    S("swarm_impact", TOY + "tiny robot bumblebee bonking into rock, small buzzy pop and crumble", 0.6, 3, 0.6),
    S("rock_crumble", TOY + "chunk of rock breaking and crumbling into pebbles, light and satisfying", 0.9, 3, 0.7),
    # --- pickups ---
    S("ore_pickup", TOY + "sparkly magical pickup chime, quick bright twinkle, collecting a gem", 0.6, 3, 0.6),
    S("ore_pickup_rare", TOY + "big shimmering sparkle pickup, rising magical glissando with bell chime, rare gem found", 1.5, 1, 0.8),
    S("moonmilk_pop", TOY + "opal crystal popping like a big soap bubble with a milky glassy sparkle", 0.7, 2, 0.8),
    # --- movement ---
    S("jetpack_loop", TOY + "cute toy-like sci-fi jetpack thruster, steady soft airy whoosh with gentle bubbly hum, continuous", 4, 1, 0.5, loop=True),
    S("jetpack_start", TOY + "small jetpack igniting, puff and whoosh as it kicks on", 0.8, 1, 0.7),
    S("footstep_rock", TOY + "single soft footstep on gravelly rock, small boot step", 0.35, 4, 0.5),
    S("land_thud", TOY + "small character landing on rocky ground, soft thud with dust crunch", 0.5, 2, 0.7),
    S("bungee_zip", TOY + "elastic bungee tether reeling in fast, stretchy zip whoosh", 1.5, 1, 0.7),
    # --- alerts / tools ---
    S("scanner_ping", TOY + "sci-fi sonar scanner ping, gentle bright ping with soft echo", 1.5, 1, 0.7),
    S("air_alert_beep", TOY + "friendly warning beep, two soft electronic beeps, low air reminder", 0.8, 1, 0.8),
    S("air_critical_alarm", TOY + "urgent but cute alarm, fast repeating electronic beeps, cartoon, not scary", 1.5, 1, 0.8),
    S("blackout_whoosh", TOY + "dizzy fading whoosh, everything going dark, soft downward swoosh and muffled", 2.0, 1, 0.8),
    S("teacup_launch", TOY + "small teacup-shaped spaceship lifting off, rocket whoosh with a porcelain clink", 3.0, 1, 0.8),
    S("teacup_land", TOY + "small spaceship touching down, thruster sigh, soft porcelain clink and thump", 2.0, 1, 0.8),
    S("door_hiss", TOY + "sci-fi airlock door sliding open with pneumatic hiss", 1.2, 1, 0.7),
    # --- economy / UI ---
    S("cash_register", TOY + "cheerful old cash register cha-ching with bell", 1.0, 1, 0.8),
    S("sell_coins_cascade", TOY + "cascade of many coins pouring and jingling into a pile, rewarding", 2.0, 1, 0.8),
    S("upgrade_buy", TOY + "happy upgrade purchase chime, bright ascending bells and sparkle, reward", 1.2, 1, 0.8),
    S("cant_afford", TOY + "soft rubbery bonk, gentle negative UI sound, cute", 0.4, 1, 0.7),
    S("ui_click", TOY + "soft plastic toy button click, UI", 0.25, 1, 0.6),
    S("ui_hover", TOY + "very short soft airy tick, subtle UI hover blip", 0.2, 1, 0.4),
    S("ui_back", TOY + "soft UI back button, short downward boop", 0.3, 1, 0.6),
    S("toast_pop", TOY + "notification pop, light bubbly pop with tiny chime", 0.4, 1, 0.6),
    S("achievement_fanfare", TOY + "short triumphant fanfare, toy trumpet and bells, achievement unlocked", 2.5, 1, 0.8),
    S("request_complete", TOY + "task complete jingle, cheerful three-note marimba and chime", 1.5, 1, 0.8),
    S("find_curio", TOY + "magical discovery sound, shimmering harp glissando and twinkling sparkles, wonder", 2.5, 1, 0.8),
    S("collection_complete", TOY + "collection completed celebration, music box flourish with bells and sparkle", 3.0, 1, 0.8),
    # --- poppers ---
    S("popper_fuse", TOY + "cartoon bomb fuse fizzing and sparkling briefly", 1.5, 1, 0.7),
    S("popper_blast", TOY + "cartoon popper explosion, big soft boom with confetti pop and rock debris, fun not scary", 1.5, 1, 0.9),
    S("rocket_tunnel", TOY + "small burrowing rocket whooshing and drilling through rock, rumbling tunnel", 2.5, 1, 0.8),
    S("gulp_seed", TOY + "mini black hole whoomp, deep swirling suck-in and gulp, cartoon", 2.5, 1, 0.9),
    # --- cannons ---
    S("cannon_pea_pop", TOY + "pea shooter cannon firing, small cute pop", 0.4, 1, 0.6),
    S("cannon_acorn_rapid", TOY + "rapid-fire acorn autocannon, quick burst of woody thunks", 1.2, 1, 0.6),
    S("cannon_root_rumble", TOY + "root driller burrowing into rock then bursting out, deep earthy rumble and crack", 2.0, 1, 0.7),
    S("cannon_rail_zap", TOY + "railgun shot, charged electric zap and sharp twang, sci-fi", 1.2, 1, 0.7),
    S("cannon_mortar_boom", TOY + "pumpkin mortar firing, hollow thoomp then distant soft boom", 1.8, 1, 0.8),
    S("cannon_rocket_salvo", TOY + "salvo of small carrot rockets launching in quick succession, whooshes", 2.0, 1, 0.7),
    S("cannon_sunflower_beam", TOY + "sweeping orbital sunflower laser beam, warm bright hum rising and sweeping", 3.0, 1, 0.7),
    S("cannon_sky_rake", TOY + "carpet bombardment of many soft distant booms in a rolling sequence, cartoon", 3.0, 1, 0.7),
    S("cannon_seed_of_night", TOY + "mysterious seed opening a mini black hole, deep magical whoosh and implosion", 3.0, 1, 0.9),
    # --- events ---
    S("pebble_shower_warning", TOY + "whistling falling pebbles from the sky with warning chime, incoming", 2.0, 1, 0.8),
    S("sun_sneeze_warning", TOY + "giant cartoon sneeze wind-up, ah-ah-ah building whoosh with rising warning tone, no words", 2.5, 1, 0.8),
    S("grumble_rumble", TOY + "rumbling earthquake, low grumbly ground shaking with rocks rattling", 3.0, 1, 0.8),
    S("drone_hum_loop", TOY + "small friendly helper robot drone hovering, continuous soft propeller hum", 4, 1, 0.4, loop=True),
    # --- morning rituals ---
    S("tea_pour", TOY + "pouring tea into a porcelain cup, gentle liquid pour", 2.0, 1, 0.7),
    S("cookie_crunch", TOY + "biting a crunchy cookie, crunch", 0.8, 1, 0.7),
    S("water_leaf", TOY + "small watering can sprinkling water on a plant leaf", 1.5, 1, 0.6),
    S("sleep_snore", TOY + "cute tiny creature snoring softly, sleepy whistle snore", 3.0, 1, 0.6),
    S("kettle_whistle", TOY + "tea kettle starting to whistle, rising cheerful whistle", 2.5, 1, 0.6),
]

# ---------------------------------------------------------------- VO
VOICES = {
    "clover": dict(voice_id="0rEo3eAjssGDUCXHYENf", name="Grandma Rachel - Wise Southern Senior (ElevenLabs library)",
                   settings=dict(stability=0.5, similarity_boost=0.75)),
    "grumble": dict(voice_id="6qtlupOXBYtv2nYY2VgL", name="Grav - Deep, Dark & Sinister (ElevenLabs library)",
                    settings=dict(stability=0.5, similarity_boost=0.75)),
    "mossby": dict(voice_id="7cOBG34AiHrAzs842Rdi", name="Tarquin - Posh & English RP (ElevenLabs library)",
                   settings=dict(stability=0.5, similarity_boost=0.75)),
    "pip": dict(voice_id="rBkiq5ZQ43ogwd6i4uIQ", name="Peanut - Tiny & Peppy (ElevenLabs library)",
                settings=dict(stability=0.0, similarity_boost=0.75)),
}

# (speaker, trigger, tts_text_with_v3_tags) - subtitle text = tags stripped
_V = [
    # Grandma Clover -------------------------------------------------------
    ("clover", "clover.intro", "[warmly] Testing, testing... is this thing on? Pip, dear, it's Grandma Clover at mission control. Welcome aboard the Turnip!"),
    ("clover", "clover.intro", "See that big frowny rock out the window? That's the Big Grumble. It'll bump into Hollyhock in ninety days, unless we chip it down to size."),
    ("clover", "clover.intro", "Hop in the Teacup, dig up ore, and watch your air. When the bar gets low, you scoot back to the Teacup. No heroics!"),
    ("clover", "clover.intro", "[warmly] Mossby will buy everything you dig, and I'll keep the kettle warm. Now off you pop, sprout. Hollyhock's counting on you!"),
    ("clover", "clover.morning", "[cheerfully] Good morning, sprout! Tea's brewed, cookies are counted, and the Grumble still looks grumpy. Lovely day for digging!"),
    ("clover", "clover.morning", "Rise and shine, Pip! I knitted you a new scarf. It's for your helmet. [chuckles] Don't ask how that works."),
    ("clover", "clover.morning", "Morning, dear! The Grumble snored all night. Sounded like a gravel truck gargling."),
    ("clover", "clover.morning", "Up and at 'em! Don't forget to water the leaf. It gets sulky if you skip it."),
    ("clover", "clover.morning", "Good morning! I checked the charts, and the Grumble is definitely smaller. Well... a smidge. A smidge counts!"),
    ("clover", "clover.morning", "Another Shatterday, another adventure. Pack your courage, and a spare sock."),
    ("clover", "clover.morning", "Morning, Pip! When I was a miner, we dug with spoons. Uphill. Both ways. [laughs] You've got it easy!"),
    ("clover", "clover.morning", "Wakey wakey! The cookie tin is full, the Teacup is warm, and I believe in you."),
    ("clover", "clover.request_offered", "I've got a few little jobs for you today. Pick whichever one tickles your whiskers."),
    ("clover", "clover.request_offered", "Requests are in! Do one for your old gran, and there's a treat in it for you."),
    ("clover", "clover.request_offered", "Fancy a challenge, sprout? Have a look at today's requests."),
    ("clover", "clover.request_complete", "[delighted] Request complete! Oh, you clever bean. Your reward's on its way."),
    ("clover", "clover.request_complete", "[laughs] You did it! I'm doing a little dance in my chair. Don't tell anyone."),
    ("clover", "clover.request_complete", "That's the job done! Gran is proud. Very proud indeed."),
    ("clover", "clover.air_low", "Pip, your air's getting low. Time to start heading for the Teacup, dear."),
    ("clover", "clover.air_low", "Thirty seconds of air, sprout. Follow the arrow home!"),
    ("clover", "clover.air_low", "Air's running thin! Wrap it up and scoot on back, please."),
    ("clover", "clover.air_low", "Mind your bubbles, Pip! The Teacup's waiting for you."),
    ("clover", "clover.air_critical", "[urgently] Ten seconds! Pip, home, now! Use the bungee if you have to!"),
    ("clover", "clover.air_critical", "[urgently] Air's nearly gone! Hurry, hurry, hurry!"),
    ("clover", "clover.blackout_rescue", "Gotcha! The rescue rocket's bringing you home. We lost some cargo, but I've still got you."),
    ("clover", "clover.blackout_rescue", "[sighs] Oh, my heart! Don't scare me like that. The rescue rocket's on its way, sprout."),
    ("clover", "clover.blackout_rescue", "[gently] Easy does it, dear. You're safe. Half your cargo floated off, but cargo's replaceable. You're not."),
    ("clover", "clover.cargo_full", "Your pouch is full to bursting! Head back to the Teacup and cash in."),
    ("clover", "clover.cargo_full", "No more room in the cargo, dear. Time to go sell that lovely haul."),
    ("clover", "clover.first_tool.hammer", "A Thumper Hammer! Now that's a proper tool. Give that rock a good bonk."),
    ("clover", "clover.first_tool.drill", "The Twirly Drill! Whee! Mind your ears, sprout, it's a noisy one."),
    ("clover", "clover.first_tool.laser", "A Sunbeam Laser? Goodness. In my day, we just glared at rocks really hard."),
    ("clover", "clover.milestone.10", "Ten percent of the Grumble, gone! That's a whole lot of rock, sprout. Keep it up!"),
    ("clover", "clover.milestone.25", "A quarter of the Grumble, dug and done! I've put a gold star on the fridge."),
    ("clover", "clover.milestone.50", "[laughs] Halfway there! The Grumble's looking more like a Mumble now."),
    ("clover", "clover.milestone.75", "Seventy-five percent! Hollyhock is cheering. I can hear them all the way up here!"),
    ("clover", "clover.milestone.90", "Ninety percent! Just a little bit left. You can do this, Pip. I know you can."),
    ("clover", "clover.ending.win", "[joyfully] You did it, Pip! Hollyhock is safe! And... oh! Is that a tiny Grumble in your pocket? Well, bring it to the festival, dear!"),
    ("clover", "clover.ending.lose", "[gently] It's alright, sprout. We gave it our very best. Let's put the kettle on, and try again together."),
    # The Big Grumble ------------------------------------------------------
    ("grumble", "grumble.land", "[grumbling] Oh, it's YOU again. The little fuzzy one with the pickaxe."),
    ("grumble", "grumble.land", "Hmph. Land wherever you like. I'm not watching. [pause] I'm totally not watching."),
    ("grumble", "grumble.land", "Back so soon? Don't you have anything better to do? [pause] Me neither."),
    ("grumble", "grumble.land", "[sarcastically] Welcome to my face. Please wipe your boots."),
    ("grumble", "grumble.land", "[laughs] Ha! You'll never dig through me. I'm VERY thick. My mum said so."),
    ("grumble", "grumble.land", "[sarcastically] Oh great, the Teacup. Clink, clink. Very scary."),
    ("grumble", "grumble.dig_face", "[shouting] Hey! That's my nose!"),
    ("grumble", "grumble.dig_face", "Oi! Stop tickling my cheek!"),
    ("grumble", "grumble.dig_face", "Ow, ow, ow! Not the eyebrow! I worked hard on that eyebrow!"),
    ("grumble", "grumble.dig_face", "[annoyed] Do you MIND? That's my chin!"),
    ("grumble", "grumble.dig_face", "Ah... ah... AH-CHOO! [annoyed] Stop digging up my nose!"),
    ("grumble", "grumble.dig_face", "Quit it! That's my good side!"),
    ("grumble", "grumble.dig_face", "Hey! I was saving that frown!"),
    ("grumble", "grumble.dig_face", "Hee hee, that tickles! I mean... that HURTS. Very much. Grr."),
    ("grumble", "grumble.milestone.10", "Hey! Somebody's been eating my rocks! I feel... lighter."),
    ("grumble", "grumble.milestone.25", "A quarter gone?! I'm going to need a smaller hat."),
    ("grumble", "grumble.milestone.50", "[panicked] Half of me is missing! Which half? THE GOOD HALF!"),
    ("grumble", "grumble.milestone.75", "[panicked] Stop, stop! I'm practically a boulder now! Boulders have feelings too!"),
    ("grumble", "grumble.milestone.90", "[sadly] I'm so small... I'm basically a pebble with opinions."),
    ("grumble", "grumble.event.pebble_shower", "[laughs] Pebble shower! Ha! Bet you didn't bring an umbrella!"),
    ("grumble", "grumble.event.pebble_shower", "Incoming! Little rocks, for a little miner!"),
    ("grumble", "grumble.event.sun_sneeze", "Ooh, the sun's got the sniffles! Better hide, fuzzball!"),
    ("grumble", "grumble.event.sun_sneeze", "[laughs] Bless you, sun! Heh heh. Run along and hide, little digger."),
    ("grumble", "grumble.diary.1", "[softly] Dear diary. Space is very big... and very quiet. Nobody ever waves at a rock."),
    ("grumble", "grumble.diary.2", "[softly] Dear diary. I saw a planet covered in flowers today. Somebody was having a party. I wasn't invited. Rocks never are."),
    ("grumble", "grumble.diary.3", "[softly] Dear diary. The little digger came back again. It's annoying. It's also... the first visitor I've had in a thousand years."),
    ("grumble", "grumble.diary.4", "[softly] Dear diary. I wasn't trying to crash. Honest. I just wanted to see the flower festival up close."),
    ("grumble", "grumble.tiny", "[surprised] Oh! I'm tiny! I'm... actually kind of adorable?"),
    ("grumble", "grumble.tiny", "[hopeful] Can I really come to the festival? With YOU? I promise I won't bump into anything."),
    ("grumble", "grumble.tiny", "[happy] Best. Shatterday. Ever."),
    # Mossby Mole ----------------------------------------------------------
    ("mossby", "mossby.greet", "[delighted] Ah, a customer! Welcome to the Moss and Mole Trading Post. Do mind the moss."),
    ("mossby", "mossby.greet", "Pip, my dear burrower! What delightful rubble have you brought me today?"),
    ("mossby", "mossby.greet", "Splendid, splendid! Come in, come in. Everything's for sale, except my monocle."),
    ("mossby", "mossby.greet", "Good day! Shiny rocks in, shiny coins out. That's the Mossby way."),
    ("mossby", "mossby.big_sale", "[gasps] Oh my word! What a haul! I may need a bigger till."),
    ("mossby", "mossby.big_sale", "Goodness gracious, that's a fortune in ore! A pleasure doing business!"),
    ("mossby", "mossby.big_sale", "[delighted] Marvellous! Simply marvellous! My whiskers are positively trembling."),
    ("mossby", "mossby.price_tip.starjam", "[whispers] Psst. Starjam is UP today! Sticky fingers, fat wallets."),
    ("mossby", "mossby.price_tip.voidberry", "Voidberries are fetching a pretty penny today. Just between us moles."),
    ("mossby", "mossby.price_tip.frostcandy_low", "Frostcandy is a touch cheap today, I'm afraid. Perhaps hold on to it?"),
    ("mossby", "mossby.price_tip.moonmilk", "Moonmilk prices are simply sky-high today! Do sell it before it pops."),
    ("mossby", "mossby.cant_afford", "Ah. Bit short on coins, old bean. Come back after another dig."),
    ("mossby", "mossby.cant_afford", "Terribly sorry. The price is the price, even for you, dear Pip."),
    ("mossby", "mossby.goodbye", "Toodle-oo! Dig deep, and come back rich!"),
    ("mossby", "mossby.goodbye", "Farewell! Do give the Grumble a good bonk for me."),
    # Pip (non-verbal) -----------------------------------------------------
    ("pip", "pip.jump", "[effort] Hup!"),
    ("pip", "pip.jump", "[effortful] Hnn-hup!"),
    ("pip", "pip.wheee", "[excited] Wheeeeee!"),
    ("pip", "pip.oof", "[pained] Oof!"),
    ("pip", "pip.oof", "[grunts] Ugh... oof."),
    ("pip", "pip.yay", "[excited] Yaaaay!"),
    ("pip", "pip.yay", "[giggles] Hee hee! Yay!"),
    ("pip", "pip.curious", "[curious] Hmm?"),
    ("pip", "pip.gasp", "[gasps] Hah!"),
    ("pip", "pip.yawn", "[yawns] Hmmmmh..."),
    ("pip", "pip.pant", "[panting] Hah... hah... hah..."),
    ("pip", "pip.aww", "[sad] Awww..."),
]


def vo_lines():
    import re
    counters, out = {}, []
    for spk, trig, text in _V:
        base = trig.replace(".", "_")
        counters[base] = counters.get(base, 0) + 1
        vid = f"{base}_{counters[base]}"
        sub = re.sub(r"\[[^\]]*\]\s*", "", text).strip()
        out.append(dict(id=vid, speaker=spk, trigger=trig, tts=text, text=sub))
    return out
