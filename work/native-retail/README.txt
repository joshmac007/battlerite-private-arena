Battlerite native data kit | Steam public build 25058153

Extract the ZIP outside Steam. Open a terminal in that folder. Use Python 3.9+
and substitute the path to your own Battlerite install in these commands.

  py native_mod.py setup "D:\Steam\steamapps\common\Battlerite"

Setup creates a separate client folder from the installed game. With Steam
open, launch client\Battlerite.exe. Normal game modes use Battlerite's services.

To distribute your own local edits, change existing files in the new copy
under Battlerite\Localization (*.ini), Battlerite\Settings (*.sjson), or
Battlerite\Gameplay.go.bin. Then run

  py native_mod.py pack "D:\Steam\steamapps\common\Battlerite"

The ZIP contains setup code and the changed byte spans for those files.
Recipients use setup against their own copy of the same Steam build.
Other files, including replays, scripts, models and animations, are outside
this packager's scope. The starter package contains zero gameplay edits.
New champions and self-hosted retail matches are still unverified.
