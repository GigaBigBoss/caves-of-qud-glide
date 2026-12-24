Caves of Qud Glide
==================

Interpolated tile movement for `Caves of Qud <https://www.cavesofqud.com/>`_. Creatures and the
camera slide between tiles instead of jumping. Display only; game rules are unchanged.

The same walk with the mod off and on:

.. image:: media/off-vs-on.webp
   :alt: The same walk side by side, mod off on the left and mod on on the right

Holding a direction:

.. image:: media/held-direction.webp
   :alt: Walking with a direction held down, mod on

Creatures moving nearby:

.. image:: media/creatures.webp
   :alt: Creatures moving around the player, mod on

Crossing a map edge:

.. image:: media/map-edge.webp
   :alt: Walking off the edge of one map onto the next, mod on

The clips play at real speed and were recorded at about 30 frames per second. The walking is
scripted, and the creatures were spawned for the clip.

How it works
------------

The game still moves everything a whole tile at a time. Before each map render, the mod compares
every object's cell with its cell at the previous render. If a visible object moved, the mod sets
``Render.Visible`` to false during map renders and draws its own sprite of the object instead. The
sprite's position is linearly interpolated on every Unity frame::

    position = from + (to - from) * (elapsed / duration)

When the move finishes, the sprite is removed and the game draws the object again.

If an object moves again before the last move finishes, the new one starts from the sprite's current
position and goes through the tiles it hasn't reached yet. The duration shrinks to the time between
moves, with a floor of 50 ms, so held-direction walking doesn't stop at each tile.

A two-tile move is split into two steps. Anything longer, such as a teleport, isn't interpolated.

There are no Harmony patches. The mod uses the game's before-render event and after-render callback,
plus reflection on one private field (``ImposterManager.extraPool``) to tell when a rendered frame
reaches the screen.

Other effects
-------------

* The camera is interpolated too. Jumps of more than 6 tiles cut.
* Walking off a map edge scrolls to the next map.
* Fog of war and line of sight changes fade.
* Creatures face left or right as they walk.

Install
-------

Only tested on macOS.

Copy ``mod/QudGlide`` into the ``Mods`` folder in your Caves of Qud save folder. On a Mac,
``scripts/install.sh`` does this; quit the game first.

In the game, open Options > Mods, turn on mods and "Allow scripting mods", and restart. The mod is
listed as "Glide: Smooth Tile Movement".

Options
-------

Under Options > Smooth Movement:

* Smooth movement: turns the whole mod on or off.
* Glide speed: 150 ms (default) to 400 ms per tile. The presets are Space Station 13 speeds.
* SS13 diagonal timing: diagonal steps take 1.41x as long, rounded down to a multiple of 50 ms
  (200 ms at the default speed).
* Only glide the player.
* Smooth camera, facing and fog fade: on or off.
* Map change transition: off, 200, 300 (default) or 450 ms.

Code layout
-----------

* ``mod/QudGlide/Core``: timing and interpolation. No game dependency.
* ``mod/QudGlide/Adapter``: game hooks and sprites.
* ``tests``: tests that run without the game. ``scripts/verify.sh`` runs them and needs the .NET SDK.

License
-------

MIT. Caves of Qud belongs to Freehold Games. This is an unofficial mod and includes no game code.
