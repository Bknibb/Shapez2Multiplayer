# Factory Co-op 1.2.0

> [!WARNING]
> **This fork is heavily untested.** Testing so far covers startup, hosting, and automated checks on one PC. Joining from a second PC, Steam invites, and long play sessions still need verification. Use a fresh test save.

Experimental Windows fork modified on 2026-12-21. Distributed under GPL v3.
The project uses local game references. No Unity or Shapez game binaries belong
in the package. Use the build script's explicit file list.

## Build and verify

Use Windows x64, the .NET 8 SDK, a matching Steam installation and NuGet access.
From PowerShell in the repository root run the following command with your game path.

    .\Build.ps1 -GameDirectory 'A:\SteamLibrary\steamapps\common\shapez 2'

The script builds the embedded UI and mod, runs the checks, and stages
build\package\FactoryCoop. Only that staged directory goes under mods.
See [the setup guide](Guide.txt) for installation and hosting.

## Provenance

* [Bknibb/Shapez2Multiplayer](https://github.com/Bknibb/Shapez2Multiplayer/tree/5ab336eb31018eefbc2cfbae90e6229f455c9e96) at 5ab336e, GPL v3, modified in this repository.
* [Bknibb/Shapez2UILib](https://github.com/Bknibb/Shapez2UILib/tree/934bb88e6566fa647775b632823da4cbf6f23281) at 934bb88, GPL v3, embedded and initialized by the mod in ui.
* ENet-CSharp and enet.dll come from the upstream repository, credited to
  [ENet-CSharp](https://github.com/nxrighthere/ENet-CSharp).
* NuGet provides HarmonyX 2.16.1, MonoMod, Mono.Cecil, K4os LZ4 and xxHash,
  and Microsoft runtime support libraries. See the included licenses.
* The fork is independent. Reproduce bugs on upstream before reporting them there.

## Changes

* A connection owns its ordered transfer queue. Each frame has a protocol
  identifier, sequence number, total compressed size and offset. Only accepted
  sends advance the queue. Reliable ENet and Steam transport handle retransmission.
  Stale preview packets (cursors, mass selections, and blueprint placement
  indicators) are dropped under backpressure. ENet peer timeouts are raised for
  large factory loads, disconnect reasons are flushed before close, a version
  check precedes save transfer, and stalled peers time out.
* The main thread handles network events during loading, and failed save loads
  disconnect cleanly. Disconnect purges stale join, pause-dialog and deletion
  state. The host defers decoding and buffers relayed payloads while peers are
  connecting, forwards payloads with sender IDs, and continues broadcasting when
  another player fails.
* Research serialization now reads 64-bit counts. The host schedules purchases
  once and verifies job levels. Replicated rewards are applied before currency
  corrections. Building deletion consumes the entire record on a missing tile.
* The UI library is bundled and conflicting HarmonyX / UILib mods are declared.
  Three Emit forwarding assemblies support Unity Mono. Steam lobbies check the
  matching fork build before joining. The API is tied to game 1.3 and the
  protocol is incompatible with upstream.

## Coverage

The checks run against the built mod and installed game types. They exercise
research serialization, relay rules, queue ordering, retries, size/sequence
checks, broadcast failures and a real ENet host with two loopback clients.
The clients exchange synthetic payloads. These checks do not instantiate the
Unity player, log in to Steam or verify deterministic simulation.
