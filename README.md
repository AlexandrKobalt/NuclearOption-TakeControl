<p align="center">
  <img src="icon.svg" alt="" width="128">
</p>

<h1 align="center">Kobalt Take Control</h1>

<p align="center">
  <a href="https://store.steampowered.com/app/2168680/Nuclear_Option/"><img src="https://img.shields.io/badge/Nuclear%20Option-0.35-orange.svg" alt="Game version"></a>
  <a href="https://github.com/AlexandrKobalt/NuclearOption-TakeControl/releases"><img src="https://img.shields.io/github/downloads/AlexandrKobalt/NuclearOption-TakeControl/total" alt="Downloads"></a>
  <a href="LICENSE"><img src="https://img.shields.io/badge/license-MIT-blue.svg" alt="License: MIT"></a>
</p>

A mod for **Nuclear Option** that lets you take control of friendly AI units and give your own unit to the AI. For now it works with aircraft only.

## How to use

Press `F7`:

- **You control a unit** - it goes to the AI, and you stay with it as a spectator.
- **You do not control a unit** - you take the selected one. To select a unit, click it on the map.

You can take any unit of your side that no other player controls. If a unit cannot be taken, a message on the screen says why.

The key can be changed in the game's control settings: **Take / Give Control**, in the list of flight controls.

## Installation

1. Install [BepInEx 5](https://github.com/BepInEx/BepInEx) (Mono, x64) into the game folder - or let **NOMM** (Nuclear Option Mod Manager) do it.
2. Put `Kobalt.TakeControl.dll` into `Nuclear Option/BepInEx/plugins/Kobalt.TakeControl/`.

### Multiplayer

The **host** and every player who wants to use the mod must have it installed.

**Multiplayer has not been tested yet.**

## Building from source

Requires the .NET SDK and an installed copy of the game with BepInEx.

```
dotnet build -c Release -p:GameDir="C:\path\to\Nuclear Option"
```

The project references the game's own assemblies from `GameDir` (they are not included in this repository). A successful build copies the DLL into `BepInEx/plugins/Kobalt.TakeControl/`.

## License

[MIT](LICENSE). The mod ships no assets taken from the game. Nuclear Option is a game by Shockfront Studios; this is an unofficial community mod and is not affiliated with them.
