Caves of Qud Glide
==================

Smooth, interpolated movement for `Caves of Qud <https://www.cavesofqud.com/>`_.

Normally, creatures in Caves of Qud jump from one tile to the next. With this mod they glide
there instead, and so does the camera. It is purely visual: turns, speed, combat and every other
game rule work exactly as before.

How it works
------------

The game still moves a creature a whole tile at a time. The mod only changes what you see in
between.

1. **Notice the move.** Each time the game draws the map, the mod compares where every visible
   creature is with where it was last time.
2. **Hide the original.** While a creature is gliding, the mod keeps it out of the normal map
   drawing, so you don't see it twice.
3. **Draw it in between.** The mod draws its own copy of the creature and repositions it on every
   screen frame. The position is linearly interpolated from the old tile to the new one::

       position = from + (to - from) * (elapsed time / glide time)

4. **Hand it back.** When the glide ends, the mod's copy goes away and the game draws the
   creature normally again.

If you move again before a glide has finished, the next glide starts from wherever the creature
appears at that moment, not from the tile. It passes through the tiles still ahead of it, and
speeds up to match how fast you are pressing keys, so holding down a direction looks like one
continuous motion.

Only single-tile steps glide. Teleports and other long jumps still happen instantly.

What else it smooths
--------------------

* **Camera:** camera moves glide.
* **Map changes:** walking off the edge of a map scrolls to the next one.
* **Fog of war:** changes in what you can see fade in and out.
* **Facing:** creatures turn left or right as they walk.

Install
-------

The mod was built on macOS. It has not been tested on Windows or Linux.

**On a Mac:** quit the game, then run this from the repository folder::

    scripts/install.sh

**By hand:** copy the ``mod/QudGlide`` folder into the ``Mods`` folder inside your Caves of Qud
save folder.

Then, in the game, open Options > Mods, turn on mods and "Allow scripting mods", and restart. The
mod is listed as "Glide: Smooth Tile Movement".

Options
-------

In the game, under Options > Smooth Movement:

* **Smooth movement:** turns creature gliding on or off.
* **Glide speed:** time per tile, from 150 ms (the default) to 400 ms. The presets are named after
  Space Station 13 movement speeds.
* **Diagonal timing:** diagonal steps take about 1.41 times as long.
* **Only glide the player:** everyone else moves the normal way.
* **Smooth camera**, **Face movement direction** and **Fade fog of war:** each can be turned off.
* **Map change transition:** off, fast, normal or slow.

Code layout
-----------

* ``mod/QudGlide/Core``: the timing and interpolation. It doesn't depend on the game, so it can be
  tested without it.
* ``mod/QudGlide/Adapter``: connects that to the game and draws the sprites.
* ``tests``: simulator tests for the movement. ``scripts/verify.sh`` runs them and needs the .NET
  SDK.

License
-------

MIT. Caves of Qud belongs to Freehold Games. This is an unofficial mod and includes no game code.
