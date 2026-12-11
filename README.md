# Auto Blend

![Auto Blend](demo.gif)

A mod for Probably Stolen. The blender has its own Auto Blend (right click a blender to switch it on). With this mod, a box selection dropped on a blender with Auto Blend on is blended in one go, without the lag. Needs game version 1.0.1 or later. Version 2.1.0 of the mod, the last for 0.46D, also added Auto Blend itself there.

自动搅拌：搅拌机自带自动搅拌（右键搅拌机开启）。本 mod 让开启自动搅拌的搅拌机一次性搅完框选拖入的大批物品，不再卡顿。需要游戏 1.0.1 或更新版本。

## Install

Subscribe on the [Steam Workshop](https://steamcommunity.com/sharedfiles/filedetails/?id=3845487320), or copy the `BlenderAutoBlend` folder into the game's `Mods` folder. Then activate the mod in the game's mod list and restart.

## Build

Needs Mono's C# compiler (`csc` or `mcs`) and the game installed.

```sh
./build.sh            # builds into dist/BlenderAutoBlend
./build.sh install    # also copies it into the game's Mods folder
```

Set `GAME_DIR` if the game is not in the default Steam library. Built for game version 1.0.1.5.

## License

MIT
