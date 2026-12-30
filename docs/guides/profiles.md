# Profiles

Profiles store a controller's lighting and adaptive trigger settings: the lightbar color, microphone LED mode, player LEDs, and L2/R2 effects. They are global, and each controller can be assigned one profile that is applied automatically every time it connects.

## Creating and Editing a Profile

Open **Customization → Profiles**. You can:

- **Create** a new profile with the **+** button
- **Duplicate** the selected profile to use as a starting point
- **Rename** it in the name field
- **Delete** it with the delete button

The profile editor contains the [lightbar and player LED controls](light-control.md). Select a profile from the dropdown to edit it. Enable **Override virtual controller lights** below the name to keep the profile's lighting in control when a virtual controller forwards the game's lights.

![Profile editor on the Customization page](../assets/images/profiles.png)

Edits to the profile currently assigned to the selected controller are applied immediately. Profiles are saved automatically.

## Lightbar Presets

The **Preset** list at the top of the lightbar settings fills in a ready-made look: PlayStation blue, Night, Ocean, Ember, Rainbow, Police (a slow red and blue fade), Battery level, Music and Off. A preset changes only the lightbar settings its mode uses; the name, LEDs, triggers and sticks stay as they are. The preset is not saved: the list shows the one that matches the current lightbar, or **Custom** after you change something.

## Gyro Aiming

Tilting and turning the controller moves the **right stick of the virtual controller** (DualSense, DualShock 4 or Xbox 360). It works only through the virtual controller: without one nothing happens, and it never moves the mouse. The motion sensor data passed to a virtual DualSense or DualShock 4 is not changed.

!!! warning
    Do not use the virtual controller in games protected by anti-cheat software. Some of them ban virtual controllers.

| Setting | Meaning |
|---|---|
| **Move the right stick** | Off (default), While L2 is held, While touching the touchpad, or Always |
| **Sensitivity** | 1 to 100. At 100 a turn of 60 degrees per second fully deflects the stick, at 1 it takes 720 |
| **Game deadzone** | 0 to 30 percent (default 15). Any gyro movement starts beyond it, so the game does not swallow slow aiming |
| **Invert horizontal / vertical** | Swaps left and right, or up and down |

The gyro movement is added to the physical right stick. A stick pushed all the way stays where it is. Very slow rotation (below about 1.5 degrees per second) is ignored.

## Exporting and Importing

The export button saves the selected profile to a `.json` file, together with the program and window title of the [Auto Profiles](auto-profiles.md) rules that use it. Folder names are removed from program paths, and nothing about your controllers, the virtual controller, hiding or audio is written.

The import button adds the profile under a free name without overwriting anything or assigning it to a controller. If the file names programs, you are asked whether to link them; linked rules only switch the profile and leave every other rule setting unchanged. A program that already has a rule is skipped.

## Adaptive Triggers

Each trigger in a profile can be left unchanged, set to **Off**, or given an [effect](rumble-and-triggers.md#adaptive-triggers). Pick a built-in preset (pistol, heavy trigger, machine gun, bow, brake pedal, gas pedal) to fill in the mode and sliders, then adjust them as you like.

A profile effect applies while the game has no trigger effect of its own, and returns when the game switches its effect off. Turn on **Override game triggers** to keep the profile's effects even while the game sets some. A matching [Auto Profile](auto-profiles.md) rule's triggers and the output test still come first.

## Sticks

Each stick has a **Deadzone** (0 to 50 %) and a **Sensitivity** (negative is finer near the centre, positive is faster). A small preview shows the raw position of the selected controller and, in the accent color, what games receive with the profile you are editing.

**Calibration** belongs to the controller, not the profile. Choose **Start**, let go of both sticks until the instruction changes, rotate both sticks around their edges a few times, and choose **Finish**. **Reset** removes it.

These settings only reach games through the [virtual controller](virtual-controller.md); games that read the physical controller are unaffected.

## Binding Profiles to Controllers

Assign a profile on the **Device Info** page under **Assigned Profile**. Each controller is identified by **MAC address**, with a device path fallback when the MAC is unavailable.

When an assigned controller connects, its profile is **applied automatically**. Use **Re-apply profile** on the Device Info page to push the assigned profile to the controller again.

!!! tip
    Assigning by MAC address means you can own multiple controllers with different lighting setups — for example one per player — and each gets its own look the moment it connects.

## Switching Profiles Automatically

To change profiles based on the focused program instead of the connected controller, use [Auto Profiles](auto-profiles.md) — for example a different profile (and virtual controller mode) per game.
