## [Unreleased]

## [0.3.6] - 2027-01-01

## Added
- Ladders
- Dyes
- Dyed Clay
- Candles
- Dyed Candles

## Fixed
- Structure generation not deterministic

## [0.3.5] - 2026-12-31

## Fixed
- Client crashing in multiplayer session
- Gaps between structures in system
- Continuous chunk edits not changing mesh 

## [0.3.4] - 2026-12-30

## Changed
- Massively improved memory efficiency (~2GB)
- Improved atmosphere rendering speed (~10-15ms)
- Octree splitting logic to be slightly less greedy whilst preserving balance rule

## Fixed
- Loading crash due to lack of paging large GPU buffer allocations
- Keep Inventory not working sometimes due to race condition on respawn
- Bug when pen selection box is inverted

## [0.3.3] - 2026-12-28

## Added
- Sounds for UI, interactions and entities
- Default config and ways to change the default
- Display settings for brightness and shading

## Changed
- Simplified behavior responsibilities
- Cumulus and cirrus cloud generation (thinner clumped clouds)
- Atmosphere biome height interpretation, so clouds are at constant height above sea-level
- Audio events now use a registry which is configurable to users

## Fixed
- Ridable movement on horses and camels
- Made clients unable to change server-side settings
- Chests breaking keybinds when spamming
- Events run local first now so server handlers can override context before sent to client
- Made boats faster


## [0.3.2] - 2026-12-25

## Fixed
- Lasso not spawning when cast
- Entities getting stuck in chasing

## Changed
- Improved UI for pen

## Added
- Traps: BearTrap, CrabPot, CircleFunnelTrap

## [0.3.1] - 2026-12-21

## Fixed
- Baked lighting not working on windows
- Dynamic Bindings not working for upcasting
- Hooked entity item using wrong material

## [0.3.0] - 2026-12-21

## Added
- Villages and village generation
- Falloff of sun scatter samples away from camera to concentrate foreground detail

## Changed
- Heavily redesigned jigsaw structures to be far more terrain aware
- Semantics on metadata generation

## Fixed
- Camera rotation based Luminance Basis causing shadow creep
- Raycast radius too large causing undesired targetting
- MemoryBuffer not testing allocation size against system limitations causing hidden loading failures.
- Race conditions with relations
- Noise precision FPE causing checks failing to match terrain
- Light Baking using wrong dispatch counts causing missed bakes
- Camel damaged by cactus
- Structures with solid air voxels

## [0.2.18] - 2026-12-07

## Fixed
- Added support for DX11 and all Non Dynamic Type Buffer Binding languages
- Entities getting stuck in switching states due to improper shared pathfinder usage

## [0.2.17] - 2026-12-04

## Added
- In game chat feature
- Server configured guardrails on joining multiplayer sessions of unsupported versions
- URL defaults depending on build version.

## Fixed
- Missing starbox in automated build

## [0.2.16] - 2026-12-04

## Changed
- Moved network transport to work on a background thread so it doesn't stall game

## Fixed
- Fire not illuminating surroundings
- Bug where accumulated change can be coalesced into old update before snapshot wipes it.
- Hotbar Selected slot not clearing color when released.

## [0.2.15] - 2026-12-02

## Added
- Proper sign-in auth flows for Unity and Google
- Side panel on Select Screen to clearly show supported modes
- Reload button on multiplayer select screen
- Guest Ids for non-named players

## Changed
- Friction now is proportional to timeStep making it tickrate independent
- Density falloff near the surface is sharper and produces much more consistent solid terrain near the surface
- Increased terraform speed universally by a factor of 4

## Fixed
- Accidental 0 recovery rate causing recovering inventories impossible
- Structure Generation sometimes gets cut off

## [0.2.14] - 2026-11-29

## Fixed
- Startup placement now tests multiple positions to place player at optimal position

## [0.2.13] - 2026-11-29

## Changed
- Added 3D environment to main menu
- Revamped main menu animations
- Animal animation sets to main menu screen

## Fixed
- Added an ambient light floor to shading so world is never too dark

## [0.2.12] - 2026-11-23

## Changed
- Liquid materials only update on changes
- Sun-aligned 3D cache now stores luminance not optical depth
- Improved cloud generation 
- Diminished underwater ground extinction

## Fixed
- Added names to all behavior settings

## [0.2.11] - 2026-11-21

## Changed
- Multipedal entities can now rotate their head to better grasp the terrain

## Added
- Visual indicator of animals rotting

## Fixed
- Dead animals making noises on attacked
- Fire not applying burning effect
- Improved leg recovery for multipedal entities

## [0.2.10] - 2026-11-20

## Fixed
- Horses not generating

## [0.2.9] - 2026-11-20

## Changed
- Increased player pickup speed

## Fixed
- Settings error due to strict value-type references rule being broken
- Missing members when cloning updated settings
- Collecting rates are per second

## [0.2.8] - 2026-11-20

## Added
- Statistic window toggled by F5 showing entity populations and coordinates
- Safeguards along all runtime tasks to prevent errors breaking unrelated routines

## Changed
- Item amount formatting to a more readable 2 decimal places

## Fixed
- Dead player entities not despawning
- Dead player entities erroring when collected
- Pine trees with leaves not connected to the trunk

## [0.2.7] - 2026-11-19

## Fixed
- EItem material is not set causing missing texture

## Changed
- Boats(All Entities) are now behavior entities

## [0.2.6] - 2026-11-17
## Added
- New underwater mecha monster, Tholechos
- Proper projectile sounds to every non-arrow projectile

## Fixed
- Atmospheric edge bleeding due to remainder depth lerping
- Projectile launch sometimes causes NaN bug

## Changed
- Materials now use only two atmospheric factors, scattering and absorption

## [0.2.5] - 2026-11-12
## Fixed
- Bug with missing binding causing missing surface and cave biome entities
- Fixed bug with coral decaying into gas

## [0.2.4] - 2026-11-10

## [0.2.3] - 2026-11-10

### Added
- Custom model mesh generation
- Torch material

### Changed
- Chests now use custom model
- Furnaces now use custom model
- Pestles now use custom model
- A Voxel's Metadata now holds a set of objects

### Removed
- Ember material

## [0.2.2] - 2026-11-08
### Added
- Goat animal with jumping
- Unified editor for biome placement
- Cliff biome

### Changed
- Surface Biomes use steepness now not influence offset
- Changed sizes of certain biomes
- Entities will try to jump when path is obstructed instead of immediately giving up.

### Fixed
- NaN position causing unrecoverable entity errors
- Missing null checks for player loading for multiplayer clients

## [0.2.1] - 2026-11-03

### Added
- Fishing rod model

### Fixed
- Armor not showing in multiplayer
- Monster appendages detached for clients in multiplayer
- Structures somtimes cut off

## [0.2.0] - 2026-11-01

### Added
- Support for multiplayer via P2P connections
- Usage of custom protocol and endpoint setup in ArterraResources
- Added Multi-sourced generation drivers 
- Added armor models that show on equip

### Fixed
- Used simplex gradients and warp jacobian to more accurately simulate erosion
- Greatly improved player animations
- Armor UI was not showing

## [0.1.1] - 2026-09-24
### Added
- In game volume controls
- Dimming of sun flare in sky if sun is obscured by atmospheric effects

### Changed

- UI and text font for procedural main menu options panel, and in-game pause menu

### Fixed

- Fix bug so armor scene so character is drawn bigger
- Fix missing names for certain player settings being substituted by placeholders
- Fix options panel list entries collapsing buttons into text area when UI refreshes

## [0.1.0] - 2026-09-22
- Reduced Graphics Memory usage by refining deferred allocation strategy
- Switched Generation Pipeline (Graphics) to be rendering-async if supported
- Added animal sounds to all flying animals

### Changed
- Change Steam Release CI to use TOTP for authentication

## [0.0.1] - 2026-08-31

### Added
- Added Steam Release CI command