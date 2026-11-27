namespace Underrail.Campaign.Npcs
{
    /// <summary>The NPC studio's help pages (markup: see <see cref="UI.HelpWindow"/>).</summary>
    internal static class NpcHelp
    {
        public static readonly (string Icon, string Title, string Text)[] Pages =
        {
            ("", "Tutorial: your first NPC", @"
# Make a person, place them, let them talk
About five minutes. Nothing changes the game's own files: NPCs are saved into your campaign.

# 1. Start from a game character
1. Open the **Game characters** tab. Type a name or folder to search: generichumans\corecitycommoner is a plain townsperson,
arena\... are fighters, prototypes\... are the game's unique NPCs (Azif, Six), zones\<zone>\... are people placed in a zone
(Heidi in cc10; they appear half a minute after start).
2. Click one to look at it (body, portrait, stats), then press **New NPC** (or double-click it).

# 2. Make it yours
1. **Name**: what the player sees, e.g. Marta.
2. **Character id**: how dialogs and the game's scripts refer to this person: one word, unique, e.g. marta.
3. **Faction**: neutral for townspeople; a hostile faction makes them attack.
4. **Body** and **Portrait**: type to search; the preview follows. **Level**, attributes and skills set how tough they are.
5. **Talk**: the dialog they start, a path below data\Dialogs. The game's are listed; your own come with the dialog editor.
6. Press **Save** (Ctrl+S).

# 3. Place and play
1. In the map editor (switch to it: the palette refreshes) open a zone, find the NPC under your campaign's name in the palette, and click a floor tile.
2. Save the zone and start the game with **Launch UnderRail (with campaigns)**.
> NPCs are stored in a zone's layer (_L1.uzl), which a savegame copies the first time the player enters the zone: test with a save that hasn't been there yet."),

            ("", "What the fields mean", @"
# Who
- **Name**: shown over the head, in dialogs and in combat.
- **Character id**: the person's identity for dialogs (they address the NPC by it), quests and scripts. Keep it unique in your campaign.
- **File id**: the file name of the definition and palette item; fixed once saved, because placed copies refer to it. **Copy** makes a new NPC with another one.
- **Level**: 1 to 30.
- **Faction**: decides who is friendly or hostile; the list holds the factions the game's characters use.

# Look
- **Body**: the character model (its animations in 8 directions). Weapons and armour from the gear change the look in the game; the preview shows the body standing.
- **Portrait**: the face in dialogs; empty for none.

# Stats
Attributes (Strength, Dexterity, Agility, Constitution, Perception, Will, Intelligence) and the 24 skills, as base values. Gear and feats come from the character it started from; editing them comes later.

# Placed copies
The map editor places a copy of the NPC with its dialog. Like the game's own NPC items, yours ask the game to refresh placed copies from the definition when a zone loads, so later changes reach them."),

            ("", "Gear", @"
# What the NPC wears and carries
- **Wearing**: by slot. Weapon1 and Weapon2 (main and other hand), Armor, Helmet, Belt, Boots, ShieldEmitter, Quick0... (grenades, medicine: anything).
- **Carrying**: the bag. Add any of the game's 1463 items: type part of the name, pick it, set how many, **Add**. Stackable items merge (3 + 2 Health Hypos = 5).
- **Equip** puts a carried item on, in the first slot it fits (an empty one first); what was there goes to the bag. **Take off** puts it back in the bag.
- What the NPC carries can be looted when they die, or stolen.

# Random gear
- The game's NPCs mostly get their gear from generators rolled when the game first creates them: e.g. Ezra's PG (Caliber_5, 50, 15, 20) is a 5 mm pistol, L50 (15, 20), worn (Primary) a level 15 to 20 weapon in hand.
- Shown as the game stores them: the generator's tag and its values (item kind, levels), chance, whether it is worn.
- **Remove** an entry so it isn't rolled. Remove them all for an NPC that has exactly the gear above.

# Tips
- A guard: a weapon in Weapon1, armor, a helmet, 2 to 4 Health Hypos carried.
- A merchant's stock is not their bag: it is a store (see Merchants). Give a merchant a little money of their own.
- Placed copies keep the gear they had when placed: place the NPC again after changing gear."),

            ("", "Merchants", @"
# Make an NPC sell things
1. **Stores** (toolbar): pick a game store close to what you want (cc_heidi sells medicine, the quartermasters weapons), press **New store from this**, name it (e.g. sample_marta).
2. Add items to its shipment: type part of a name, set how many, **Add**. **Save**.
3. Pick the store in the NPC's **Merchant** field (Talk) and **Save** the NPC.
4. In the NPC's dialog, give an answer the action **start trading** (e.g. Let's trade.).
5. Place the NPC with the map editor (a merchant needs placing again if it was placed before it was made one).

# Stores
- **Shipments**: what the merchant sells. The first arrives from the start; another can wait for a yes/no variable (When yes: context.ring_found), set by a dialog or a trigger, so the stock grows with the story.
- **Replaces what is left**: the new shipment clears what earlier ones left unsold.
- **Restocks every**: game minutes (a day is 1440); the game's stores use 90 to 4320. Empty: sold out stays sold out.
- **Takes**: the money it accepts (Stygian Coins, SGS Credits...) and **what it buys** (kinds of items) come from the store you started from.
- Random items in game stores (generators) are shown and can be removed.
- Stores are saved in data\Rules\stores; the campaign loader reads them in place of the game's (a store with a game store's name replaces it)."),

            ("", "Files", @"
# Where things go
- data\Rules\Characters\Custom\<campaign>\<id>.char: the character definition (body, character, stats, gear).
- data\Meta\Playfield\Blueprints\Locale\Custom\<campaign>\npc_<id>.upeb: the palette item that names it, with the default dialog.
The campaign plugin loads campaign definitions in place of the game's (data\Rules\Characters), so the game builds and refreshes your NPCs.

# Keys
Ctrl+S | save the NPC
F1 | this help"),
        };
    }
}
