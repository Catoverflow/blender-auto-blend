# Auto Blend

![Auto Blend](demo.gif)

A mod for Probably Stolen. Blenders get the feed dispenser's Auto Blend. Right click a blender to enable it.

自动搅拌：搅拌机也有饲料分配器的自动混合。右键搅拌机开启。

## Install

Subscribe on the [Steam Workshop](https://steamcommunity.com/sharedfiles/filedetails/?id=3845487320), or copy the `BlenderAutoBlend` folder into the game's `Mods` folder. Then activate the mod in the game's mod list and restart.

## Build

Needs Mono's C# compiler (`csc` or `mcs`) and the game installed.

```sh
./build.sh            # builds into dist/BlenderAutoBlend
./build.sh install    # also copies it into the game's Mods folder
```

Set `GAME_DIR` if the game is not in the default Steam library. Built for game version 1.0.0.16.

## License

MIT
