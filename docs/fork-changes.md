# Changes in This Fork

This is an unofficial fork of [DualSenseClient](https://github.com/DualSenseClient/DualSenseClient), based on its commit `161662c`. It is not maintained or endorsed by the original project. Version: **1.1.0-beta**.

"Tested by hand" below means tried on one Windows 10 computer with one standard DualSense. "Automated tests only" means that no person has tried it on a real controller or in the running application.

## Added Features

| Feature | How far it was tested |
| --- | --- |
| Trigger effects saved in a profile, with six presets | By hand, over USB and Bluetooth |
| Eight haptic patterns, a pattern editor, and a special action that plays one | By hand, over USB and Bluetooth |
| Stick deadzone, sensitivity and calibration (virtual controller only) | Calibration by hand; not tried in a game |
| Export and import of a profile | By hand |
| Start with Windows, hidden in the tray | The switch by hand; not tried with a real sign-in |
| Single instance: opening the application again shows the running window | By hand |
| Nine lightbar presets | Each one picked in the application; the light itself was not checked by eye |
| Recent problems, open log folder, and diagnostics export without personal data | In the application; the exported file held no user name, computer name, controller address or profile name |
| Connection quality row on the Device Info page | Seen working over USB |
| Names for screen readers on the controls | Automated tests only; no screen reader was used |
| Gyro aiming through the right stick of the virtual controller, off by default | Settings saved from the application; the movement by automated tests only, **directions not confirmed on a controller** |

## Changed Behavior

- The self-update is switched off, because it would replace this fork with the original application.
- A controller hidden from the Device Info page is shown again on exit and hidden at the next start.
- Log files are kept for 14 days, and controller addresses are masked in them.
- Notification popups wait while a full-screen game is in front.

## Fixed Problems

**Settings and shutdown**

- A damaged settings file reset everything and then overwrote the backup.
- Closing during the splash screen could empty the list of known controllers.
- Exit did not stop devices and services in order, and left trigger effects and rumble active.

**Controller connection**

- One failing event handler disconnected the controller.
- A controller that failed to open was not tried again.
- Over Bluetooth, a needed output report could be dropped as a duplicate, short reports skipped the checksum, and a failed calibration read was not repeated.
- Turning a vibration setting off could be lost after a failed write.

**Triggers, haptics and audio**

- Rules, games and the output test overwrote each other's trigger effects; a game's last effect stayed on after emulation stopped.
- Over USB, haptic patterns were silent after normal rumble, the left actuator never moved, and other programs playing on the controller were silenced.
- Playing a file with only haptics did nothing over USB.
- Audio forwarding stopped for good after one error.

**Automatic profiles, notifications and emulation**

- A delayed step could undo an automatic profile, and an audio override reset the volume boost.
- A rule that changed only the audio source had no effect.
- A notification could minimize a full-screen game.
- The virtual controller answered a game only about 64 times a second without audio forwarding; it now reaches about 945.
- Detaching a virtual controller could block controller input.

**Security**

- An update without a checksum is refused, only `https` links are opened, `usbip.exe` is searched in Program Files before `PATH`, and the downloaded HIDAPI archive is checked against a fixed hash.

## Test Results

| Check | Result |
| --- | --- |
| Build | 0 warnings, 0 errors |
| Unit tests on Windows | 2,870 passed, 0 failed, 37 skipped (they need hardware or drivers) |
| Virtual controller with the usbip-win2 driver | 38 passed; run before gyro aiming was added and not repeated since; in the final build an Xbox 360 controller was attached and detached once without problems |
| Every page of the application opened, themes switched, a profile created and deleted | No warning or error in the log; existing settings unchanged |
| Rocket League, offline, USB, Xbox 360 mode | Buttons, sticks, triggers, rumble and trigger effects worked |
| For Honor, USB, through Steam Input | Vibration follows the combat, trigger effects and PlayStation icons work |

### What Did Not Work

- **For Honor without Steam Input:** the game sent no vibration to the controller. It worked only when started from Steam, with the controller type set to XInput in the game. The virtual controller was not used, because the game has anti-cheat software.
- **Rocket League without HidHide:** no rumble was felt, most likely because the game used the physical controller. Hiding the controller solved it.

### Known Limits

- Over USB, a rumble report that arrives during a haptic pattern hides the rest of it.
- If the pairing data cannot be read when a controller connects, its name and assigned profile are missing until it reconnects.
- While emulation runs, any program on the same computer can connect to its local port.
- Choosing a button on the controller drawing of the Emulation page needs a mouse.
- Forwarding the sound of one application needs Windows build 20348 or later.

### Not Tested

- Windows 11, a computer without .NET 10, and Linux for this version
- DualSense Edge and DS5Dongle
- Any game over Bluetooth, and the DualShock 4 and DualSense modes in a game
- The virtual controller in any game with anti-cheat software: **do not use it there**, some games ban virtual controllers
- Headset output, and listening to the microphone through the virtual controller
- Sleep and resume, and repeated unplugging
- The documentation site build

See [Tested Environments](installation.md#tested-environments) for the requirements.
