namespace Underrail.Campaign.Npcs
{
    /// <summary>The dialog editor's help pages (markup: see <see cref="UI.HelpWindow"/>).</summary>
    internal static class DialogHelp
    {
        public static readonly (string Icon, string Title, string Text)[] Pages =
        {
            ("", "Tutorial: a first conversation", @"
# A greeting that remembers you, and a menu
About ten minutes. Make the NPC first (NPC studio), then press **Edit dialog…** under its Talk field.

# 1. The first meeting
1. **New**: keep the suggested name (<campaign>\<npc>). It has one NPC line: write the greeting, e.g. Well now. Nobody finds this place by accident.
2. With that line selected, under **Shown when** pick **a yes/no variable is…**, type context.marta_met, choose no, **Add**.
3. Under **Then** pick **set a yes/no variable**, context.marta_met, yes, **Add**. Next time the greeting won't show.

# 2. Meeting again
1. Select **Start**, press **NPC says** and write Back again?
2. The start says the first line whose condition holds: the first meeting is above, so it wins once; after that, Back again?

# 3. A menu of questions
1. Select the greeting, press **NPC says** and leave the text empty: an empty NPC line is a menu.
2. Select Back again?, choose the menu in **Leads to** → **Link**: both lines now lead to it.
3. Select the menu, press **Player says** for each question: What is this place?, Goodbye.
4. Select a question, **NPC says**, write the answer, then **Link** it back to the menu so the player can ask more. Goodbye needs nothing below: the dialog ends.

# 4. Save and try it
**Save**. In the NPC studio the Talk field now names it; save the NPC, place it in a zone with the map editor, play."),

            ("", "How dialogs work", @"
# Steps
- **Start**: talking begins here; the first NPC line under it whose condition holds is said.
- **NPC says**: a line of the NPC. Below it, the player's answers (offered when their conditions hold), or more NPC lines (again the first that holds). Empty text: a menu, whose answers show under the previous line.
- **Player says**: a choice. Below it, what the NPC says next. Nothing below a step ends the dialog.
- **back to**: a link to a step shown elsewhere in the tree (a loop to a menu, a shared ending). Unlink removes only that link; Delete removes the step everywhere.

# Shown when
Requirements for a step to be offered: all of them (or any one, when ticked). Variables are the game's memory: context.<name>, saved with the game; a yes/no variable never set counts as no, a number as 0.
- The player's skill or attribute at least N: the way the game gates [Persuasion 60] answers; write the tag in the answer's text yourself.
- The player has an item: by item code (data\Rules\Items).

# Then
Actions when the step is shown or chosen: set or add to variables (other dialogs and triggers can test them), start, complete or fail a quest, take or give items, give experience, start trading (the NPC must be a merchant: NPC studio, Merchant), take the player to a zone (a dialog can lead into your campaign).
- Items: type part of the name and pick it (1463 items). Giving shows ""Item acquired"" in the game. Experience is classic only and grows 1% per Intelligence point above 4; with oddity experience, reward through a quest instead.
- Quests: make your own in the **Quests** window (toolbar): name, journal text, experience. Start puts it in the journal; complete moves it to done and gives the experience; fail moves it to failed.
- A quest has no steps: set a variable next to it (context.ring_found) and test that in later steps and in triggers.
Steps from the game's own dialogs can hold more kinds (scripted jobs, cutscenes): they're shown in words where known and kept as they are.

# Keys
Ctrl+N | NPC says (a new NPC line after the selection)
Ctrl+A | Player says (a new answer under the selected NPC line)
Del | delete the selected step
Ctrl+S | save
F1 | this help"),
        };
    }
}
