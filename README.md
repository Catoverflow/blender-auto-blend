# Auto Blend

![Auto Blend](demo.gif)

A mod for Probably Stolen. Blenders get the feed dispenser's Auto Blend: right click a blender to enable it. Since game version 1.0.1 the game has this built in, and the mod leaves it to the game. On every version, a box selection dropped on a blender with Auto Blend on is blended in one go, without the lag.

自动搅拌：搅拌机也有饲料分配器的自动混合，右键搅拌机开启；游戏 1.0.1 起自带这个功能，本 mod 交给游戏处理。所有版本上，开启自动搅拌的搅拌机都会一次性搅完框选拖入的大批物品，不再卡顿。

## Install

Subscribe on the [Steam Workshop](https://steamcommunity.com/sharedfiles/filedetails/?id=3845487320), or copy the `BlenderAutoBlend` folder into the game's `Mods` folder. Then activate the mod in the game's mod list and restart.

## Build

Needs Mono's C# compiler (`csc` or `mcs`) and the game installed.

```sh
./build.sh            # builds into dist/BlenderAutoBlend
./build.sh install    # also copies it into the game's Mods folder
```

Set `GAME_DIR` if the game is not in the default Steam library. Built for game version 1.0.1.2.

## License

MIT
