using System;
using System.IO;
using System.Linq;
using Microsoft.Xna.Framework;
using Underrail.Campaign.Core;

namespace Underrail.Campaign.Tool
{
    /// <summary>
    /// Prepares an in-game check of a campaign NPC talking: a test campaign with an NPC (from Ezra), its dialog (a greeting that
    /// depends on a variable; answers that start, complete and fail quests and set the variable), two quests, a new small zone
    /// holding the NPC (new, so a save has no copy of its layer yet), its locale, and a copy of a zone of another campaign with an
    /// exit leading there. Name the test campaign so it sorts before the zone's campaign (e.g. AAQuestTest); delete it afterwards.
    /// </summary>
    internal static class NpcInGame
    {
        public static void Prepare(GameRuntime game, string testCampaign, string zoneCampaign, string zoneName, int exitX, int exitY, string roomName = "qt_room")
        {
            if (Directory.Exists(testCampaign)) Directory.Delete(testCampaign, true);
            CampaignQuests.Save(testCampaign, new[]
            {
                new Quest { Name = "qt_ring", Group = "NPC test", ClassicXp = 100, OddityXp = 1, Journal = "Find Marta's ring (started by her dialog)." },
                new Quest { Name = "qt_debt", Group = "NPC test", ClassicXp = 100, OddityXp = 1, Journal = "Marta's debt: started and failed by her dialog." },
            });

            // The NPC.
            var characters = new Characters(game);
            var npc = characters.Read(characters.GameCatalog().First(c => c.Definition == "ezra").File);
            npc.Name = "Marta"; npc.Id = "qt_marta";
            // Fixed gear only: a pistol in hand, two health hypos in the bag.
            var gear = new NpcGear(game, npc);
            foreach (var r in gear.Random) gear.RemoveRandom(r);
            gear.Add(@"weapons\glock17", 1);
            gear.Equip(gear.Carried.Single(i => i.Path == @"weapons\glock17"));
            gear.Add(@"consumables\medicine\healthhypo", 2);
            // Her store: from Heidi's (cc10's merchant), with a stock of our own.
            var store = StoreDocument.NewFrom(game, Path.Combine(StoreDocument.GameFolder(game), "cc_heidi.store"));
            store.Shipments[0].Add(@"consumables\medicine\healthhypo", 7);
            store.Shipments[0].Add(@"weapons\glock17", 2);
            store.Shipments[0].Add(@"grenades\emp1", 5);
            store.Save(StoreDocument.CampaignFile(testCampaign, "qt_store"));
            characters.Save(testCampaign, "qt_marta", npc, @"campaign\qt_marta", "qt_store");

            // Her dialog.
            var d = DialogDocument.New(game, @"campaign\qt_marta", "qt_marta", "Back again? Did you find it?");
            var logic = d.Logic;
            var again = d.Start.Next[0];
            again.Condition = logic.VariableIs("context.qt_asked", true);
            var hello = d.NewNpcLine("Stranger. I lost my ring somewhere around here. Will you look for it?");
            d.Link(d.Start, hello);
            DialogNode Answer(DialogNode under, string text, string reply, params object[] actions)
            {
                var a = d.NewAnswer(text);
                d.Link(under, a);
                foreach (var x in actions) a.Actions.Add(x);
                if (reply != null) d.Link(a, d.NewNpcLine(reply));
                return a;
            }
            var look = Answer(hello, "I'll look for it.", "Thank you. Come back when you have it.", logic.StartQuest("qt_ring"), logic.SetVariable("context.qt_asked", true));
            var found = Answer(again, "Here it is.", "My ring! Thank you.", logic.CompleteQuest("qt_ring"));
            var debt = Answer(again, "I won't pay your debt either.", "Then get out.", logic.StartQuest("qt_debt"), logic.FailQuest("qt_debt"));
            Answer(again, "Anything for my trouble?", "Take these.", logic.GiveItem(@"currency\sgscredits", 350), logic.GiveItem(@"consumables\medicine\healthhypo", 2), logic.GiveExperience(250));
            Answer(again, "Take me back.", null, logic.TravelTo(zoneName, "Start"));
            var trade = Answer(again, "Let's trade.", null, logic.StartTrading());
            for (int i = 0; i < 6; i++) d.Move(again, trade, -1);
            var bye = Answer(hello, "Bye.", null);
            d.Link(again, bye);
            d.Save(Path.Combine(testCampaign, @"data\Dialogs\campaign\qt_marta.udlg"));

            // A new room with her in it, and its locale.
            var blueprints = new Blueprints(game);
            var room = ZoneDocument.New(game, roomName, 8, 8, blueprints, blueprints.All.First(b => b.Path == @"floor\cavelux"), null);
            var area = room.Area(0);
            if (!room.Waypoints(area).Any(w => (string)w.Prop("Name") == "Start")) room.AddWaypoint(area, "Start", new Vector3(2, 4, 0), room.Directions[0]);
            var marta = room.Place(area, blueprints, blueprints.Campaign(testCampaign).Single(b => b.Template == "ChT"), new Vector3(5, 4, 0));

            // Test only: she hands over what she carries and wears (the game's T13: an item moves from the NPC with entity id
            // T13:N to the player, if the NPC has it), to see her gear in the game ("Item acquired").
            var dialogFile = Path.Combine(testCampaign, @"data\Dialogs\campaign\qt_marta.udlg");
            var reopened = DialogDocument.Open(game, dialogFile);
            var menu = reopened.Nodes().First(n => n.Text == "Back again? Did you find it?");
            var hand = reopened.NewAnswer("Hand me your things.");
            reopened.Link(menu, hand);
            var items = new Items(game);
            foreach (var (path, count) in new[] { (@"consumables\medicine\healthhypo", 2), (@"weapons\glock17", 1) })
            {
                var t = Activator.CreateInstance(game.TypeForTag("T13"));
                t.Set("BA:N", Guid.NewGuid().ToString());
                t.Set("T13:IC", items.Find(path).Code);
                t.Set("T13:S", count);
                t.Set("T13:SG", true);
                t.Set("T13:N", (Guid?)(Guid)marta.Get("E2:I"));
                t.Set("T13:P", true);
                hand.Actions.Add(t);
            }
            reopened.Save(dialogFile);
            room.AddExit(area, "qt_back", new Point(0, 2), 1, 4, zoneName, "Start");
            room.Save(testCampaign, everything: true);
            var world = new World(game);
            world.SaveCampaignLocale(testCampaign, world.NewLocaleLike(roomName, "Marta's room", "cc7"));

            // The way in.
            var doc = ZoneDocument.Open(game, ZoneDocument.Catalog(game, new[] { zoneCampaign }).Single(z => z.Name == zoneName));
            doc.AddExit(doc.Area(0), "qt_toRoom", new Point(exitX, exitY), 2, 3, roomName, "Start");
            doc.Save(testCampaign);

            var problems = ZoneCheck.Run(game, room, ZoneDocument.Catalog(game, new[] { testCampaign, zoneCampaign }), testCampaign);
            foreach (var p in problems) Console.WriteLine("     check: " + p.Message);
            Console.WriteLine($"{zoneName}: exit at {exitX},{exitY} (2x3) to {roomName}, where Marta stands at 5,4; dialog {d.Name}: "
                + string.Join(" | ", d.Nodes().Select(n => $"{n.Kind} \"{n.Text}\"" + (n.Actions?.Count > 0 ? " → " + string.Join(", ", n.Actions.Cast<object>().Select(logic.Describe)) : ""))));
        }
    }
}
