# Health Overview

A code mod for [MeitouClient](https://github.com/VlcekM/MeitouClient) (not for the original Kenshi): the health of all your characters in one
window, and the orders to get them well again.

- **Everyone at a glance**: condition, blood, hunger, and every body part with its wounds, lost limbs and implants.
- **Treat** sends the nearest free medic who carries the right kit. **Treat everyone who needs it** does so for all.
- **Rest until healed** sends a character to a bed and gets it up again once it is well.
- **Warnings** when somebody is dying, badly wounded or starving, and when the kits run out.
- **Fetch** lists the implants in your storages for a missing limb; the character walks there and puts the chosen one on.
- **Several bases**: each outpost, and your houses in each town, is a base of its own. Choose one at the top of the window, or all. It shows the
  characters that belong there (with [Job Manager](https://github.com/luke1992/kenshi-job-manager), else those nearest to it) and its kits.

All my mods for the base share one window with a tab for each: open it with the **BASE** button at the bottom right,
or with **Ctrl+U**. It needs the Meitou interface.

## Install

1. Download the zip from the [latest release](https://github.com/luke1992/kenshi-health-overview/releases/latest).
2. Extract it into Kenshi's `mods` folder, so that you get `mods/HealthOverview`, and enable the mod in the launcher.
3. Do the same with [Base Core](https://github.com/luke1992/kenshi-base-core), which it needs, and put that **above** it in the mod list.

Made for MeitouClient 0.59.2. To build it yourself: `dotnet build src -c Release` (.NET 11 SDK) puts the DLL into `mod/HealthOverview`. It needs Base Core's repository beside it, built first.

## License

[MIT](LICENSE): use, change and share it freely, keeping the credit to the author.
