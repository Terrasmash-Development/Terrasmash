# SPDX-License-Identifier: GPL-3.0-or-later
"""kirby-preload: this task's job and negative controls, in a file of their own so that merging other tasks' lists
into run_private.py cannot collide with them. run_private.py calls jobs() and mutations() once each.

jobs: (name, project, parameters, expected exit code). mutations: (name, suite, file relative to the mod's source
folder, text before, text after); the text is replaced in a private copy, the suite is built over it and the run
is EXPECTED TO FAIL (exit 1).
"""


def jobs():
    return [("kirbypreload-new", "kirbypreload", [], 0)]


def mutations():
    src = "Common/Rendering/KirbyPreload.cs"
    hooks = "Common/Rendering/KirbyPreloadHooks.cs"
    return [
        # FighterCreating no longer calls the warm
        ("kirbypreload-create", "kirbypreload", src,
         "return Ensure(assets, true, baseBankAlreadyLoaded, swallowOn, copiesOn, loader); // kirby-preload-create",
         "return false; // kirby-preload-create"),
        # the effects frame no longer calls the warm (Kirby created before the cache)
        ("kirbypreload-frame", "kirbypreload", src,
         "return Ensure(assets, present, baseBankAlreadyLoaded, swallowOn, copiesOn, loader); // kirby-preload-frame",
         "return false; // kirby-preload-frame"),
        # a Mario is treated as Kirby
        ("kirbypreload-who", "kirbypreload", src,
         "bool kirby = kirbyPresent; // kirby-preload-who",
         "bool kirby = true; // kirby-preload-who"),
        # the NPC copy option gates the warm again
        ("kirbypreload-copies", "kirbypreload", src,
         "bool copies = true; // kirby-preload-copies",
         "bool copies = copiesOn; // kirby-preload-copies"),
        # the NPC swallow option gates the warm again
        ("kirbypreload-swallow", "kirbypreload", src,
         "bool swallow = true; // kirby-preload-swallow",
         "bool swallow = swallowOn; // kirby-preload-swallow"),
        # the enemy CopyMask drops Donkey Kong's bank
        ("kirbypreload-mask", "kirbypreload", src,
         "bool enemyMask = false; // kirby-preload-mask",
         "bool enemyMask = true; // kirby-preload-mask"),
        # the bank row for Donkey Kong is gone
        ("kirbypreload-dk", "kirbypreload", src,
         '"EfKbDk", // kirby-preload-dk',
         "null, // kirby-preload-dk"),
        # the copy banks are not loaded
        ("kirbypreload-banks", "kirbypreload", src,
         "loader.LoadBank(stem); // kirby-preload-banks",
         "if (false) loader.LoadBank(stem); // kirby-preload-banks"),
        # the Kb/ models are not loaded
        ("kirbypreload-models", "kirbypreload", src,
         "loader.LoadModel(model); // kirby-preload-models",
         "if (false) loader.LoadModel(model); // kirby-preload-models"),
        # the resolver is not probed
        ("kirbypreload-resolver", "kirbypreload", src,
         "loader.WarmResolvers(); // kirby-preload-resolver",
         "if (false) loader.WarmResolvers(); // kirby-preload-resolver"),
        # native fighter hats are not requested
        ("kirbypreload-native", "kirbypreload", src,
         "loader.LoadNativeHats(FighterCopyMask); // kirby-preload-native",
         "if (false) loader.LoadNativeHats(FighterCopyMask); // kirby-preload-native"),
        # the assets instance is not remembered, so the inhale frame loads the banks again
        ("kirbypreload-once", "kirbypreload", src,
         "_banks = true; // kirby-preload-once",
         "_banks = false; // kirby-preload-once"),
        # a replaced assets instance does not drop the "already warmed" bit
        ("kirbypreload-assets", "kirbypreload", src,
         "_banks = false; // kirby-preload-assets",
         "_banks = _banks; // kirby-preload-assets"),
        # the hats CopyModel loads on the first draw are not warmed
        ("kirbypreload-hats", "kirbypreload", src,
         "bool hats = true; // kirby-preload-hats",
         "bool hats = false; // kirby-preload-hats"),
        # only slot 0 counts as Kirby, so a CPU in slot 2 does not
        ("kirbypreload-slot", "kirbypreload", src,
         "if (kindAt(s) == KirbyKind) m |= 1 << s; // kirby-preload-slot",
         "if (s == 0 && kindAt(s) == KirbyKind) m |= 1 << s; // kirby-preload-slot"),
        # a real folder change keeps the Kb/ model bit (both sites: Invalidate and the identity change)
        ("kirbypreload-gen", "kirbypreload", src,
         "_models = false; // kirby-preload-gen",
         "_models = _models; // kirby-preload-gen"),
        # creation no longer reaches the gate
        ("kirbypreload-hook-create", "kirbypreload", hooks,
         "return gate.OnCreated(assets, true, baseBankLoaded, swallowOn, copiesOn, loader); // kirby-preload-hook-create",
         "return false; // kirby-preload-hook-create"),
        # the effects frame no longer reaches the gate
        ("kirbypreload-hook-draw", "kirbypreload", hooks,
         "gate != null && gate.OnFrame(assets, kirbyBaseLoaded, baseBankLoaded, swallowOn, copiesOn, loader); // kirby-preload-hook-draw",
         "false; // kirby-preload-hook-draw"),
        # leaving Kirby no longer clears the resolver
        ("kirbypreload-hook-left", "kirbypreload", hooks,
         "kirbyLeft?.Invoke(); // kirby-preload-hook-left",
         "{ } // kirby-preload-hook-left"),
        # a new folder keeps the previous Kb/ models
        ("kirbypreload-hook-evict", "kirbypreload", hooks,
         "evictModels?.Invoke(); // kirby-preload-hook-evict",
         "{ } // kirby-preload-hook-evict"),
        # a new folder keeps resolver entries probed as missing
        ("kirbypreload-hook-shapes", "kirbypreload", hooks,
         "clearShapes?.Invoke(); // kirby-preload-hook-shapes",
         "{ } // kirby-preload-hook-shapes"),
        # the hit bridge gates the native hats again
        ("kirbypreload-hook-bridge", "kirbypreload", hooks,
         "bool bridge = true; // kirby-preload-hook-bridge",
         "bool bridge = hitBridgeOn; // kirby-preload-hook-bridge"),
        # the pending request is not taken, so a later step cannot see that it was consumed
        ("kirbypreload-hook-take", "kirbypreload", hooks,
         "uint due = takeDue(); // kirby-preload-hook-take",
         "uint due = 0; // kirby-preload-hook-take"),
        # the DLL is not asked
        ("kirbypreload-hook-native", "kirbypreload", hooks,
         "rc = preload(KirbyPreload.FighterCopyMask); // kirby-preload-hook-native",
         "rc = 0; // kirby-preload-hook-native"),
    ]
