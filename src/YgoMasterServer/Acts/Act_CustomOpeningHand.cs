using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace YgoMaster
{
    partial class GameServer
    {
        const int CustomOpeningHandSetupTimeoutInSeconds = 90;
        static long nextCustomOpeningHandGeneration;

        void Act_CustomOpeningHandGetStatus(GameServerWebRequest request)
        {
            request.Player.LastCustomOpeningHandRequestTime = DateTime.UtcNow;
            WriteCustomOpeningHandStatus(request);
        }

        void Act_CustomOpeningHandSetPreference(GameServerWebRequest request)
        {
            request.Player.LastCustomOpeningHandRequestTime = DateTime.UtcNow;
            int value = Utils.GetValue<int>(request.ActParams, "mode", (int)CustomOpeningHandMode.Off);
            value = Math.Max((int)CustomOpeningHandMode.Off, Math.Min((int)CustomOpeningHandMode.HostSetsBoth, value));
            CustomOpeningHandMode mode = (CustomOpeningHandMode)value;
            request.Player.CustomOpeningHandMode = mode;

            DuelRoom room = request.Player.DuelRoom;
            if (room != null && room.Owner == request.Player)
            {
                bool matchInProgress = room.Tables.Any(x =>
                    x.State == DuelRoomTableState.Matched || x.State == DuelRoomTableState.Dueling);
                if (!matchInProgress)
                {
                    room.CustomOpeningHandMode = mode;
                }
            }
            WriteCustomOpeningHandStatus(request);
        }

        void Act_CustomOpeningHandSubmit(GameServerWebRequest request)
        {
            request.Player.LastCustomOpeningHandRequestTime = DateTime.UtcNow;
            DuelRoom room = request.Player.DuelRoom;
            DuelRoomTable table = room != null ? room.GetTable(request.Player) : null;
            CustomOpeningHandSession session = table != null ? table.CustomOpeningHandSession : null;
            string error = null;
            if (session == null)
            {
                error = "There is no active opening hand setup.";
            }
            else
            {
                int slot = Utils.GetValue<int>(request.ActParams, "slot", -1);
                bool random = Utils.GetValue<bool>(request.ActParams, "random");
                List<int> cards = Utils.GetIntList(request.ActParams, "cards");
                if (!session.SetSelection(request.Player, slot, random, cards, out error))
                {
                    session.FinalizeAfterTimeout();
                }
            }

            if (!string.IsNullOrEmpty(error))
            {
                request.GetOrCreateDictionary("CustomOpeningHand")["error"] = error;
            }
            WriteCustomOpeningHandStatus(request);
        }

        CustomOpeningHandSession EnsureCustomOpeningHandSession(DuelRoom room, DuelRoomTable table, DeckInfo d1, DeckInfo d2)
        {
            if (room == null || table == null || room.CustomOpeningHandMode == CustomOpeningHandMode.Off)
            {
                return null;
            }
            DateTime capabilityCutoff = DateTime.UtcNow - TimeSpan.FromSeconds(15);
            if (table.Player1 == null || table.Player2 == null ||
                table.Player1.LastCustomOpeningHandRequestTime < capabilityCutoff ||
                table.Player2.LastCustomOpeningHandRequestTime < capabilityCutoff)
            {
                return null;
            }
            lock (table.Entries)
            {
                if (table.CustomOpeningHandSession == null && table.State == DuelRoomTableState.Matched &&
                    table.Player1 != null && table.Player2 != null && d1 != null && d2 != null)
                {
                    Player[] players = { table.Player1, table.Player2 };
                    DeckInfo[] decks = { d1, d2 };
                    CustomOpeningHandMode sessionMode = room.CustomOpeningHandMode;
                    if (sessionMode == CustomOpeningHandMode.HostSetsBoth &&
                        room.Owner != table.Player1 && room.Owner != table.Player2)
                    {
                        sessionMode = CustomOpeningHandMode.EachPlayer;
                    }
                    int hostSlot = room.Owner == table.Player2 ? 1 : 0;
                    table.CustomOpeningHandSession = new CustomOpeningHandSession(
                        Interlocked.Increment(ref nextCustomOpeningHandGeneration),
                        sessionMode,
                        players,
                        hostSlot,
                        decks,
                        TimeSpan.FromSeconds(CustomOpeningHandSetupTimeoutInSeconds));
                }
                return table.CustomOpeningHandSession;
            }
        }

        void WriteCustomOpeningHandStatus(GameServerWebRequest request)
        {
            Dictionary<string, object> data = request.GetOrCreateDictionary("CustomOpeningHand");
            data["version"] = 1;
            data["mode"] = (int)request.Player.CustomOpeningHandMode;

            DuelRoom room = request.Player.DuelRoom;
            data["in_room"] = room != null;
            data["is_owner"] = room != null && room.Owner == request.Player;
            if (room != null)
            {
                data["room_id"] = room.Id;
                data["room_mode"] = (int)room.CustomOpeningHandMode;
                DuelRoomTable table = room.GetTable(request.Player);
                CustomOpeningHandSession session = table != null ? table.CustomOpeningHandSession : null;
                if (session != null && !session.DuelStarting)
                {
                    data["session"] = CustomOpeningHandSessionToDictionary(session, request.Player);
                }
            }
            request.Remove("Duel");
        }

        Dictionary<string, object> CustomOpeningHandSessionToDictionary(CustomOpeningHandSession session, Player requester)
        {
            lock (session.SyncRoot)
            {
                Dictionary<string, object> result = new Dictionary<string, object>();
                result["generation"] = session.Generation;
                result["mode"] = (int)session.Mode;
                result["state"] = session.State == CustomOpeningHandSessionState.Waiting ? "waiting" :
                    session.State == CustomOpeningHandSessionState.Prepared ? "prepared" : "fallback";
                result["deadline_ms"] = Math.Max(0, (int)(session.DeadlineUtc - DateTime.UtcNow).TotalMilliseconds);
                int requesterSlot = session.GetPlayerSlot(requester);
                result["my_slot"] = requesterSlot;
                result["host_slot"] = session.HostSlot;

                List<object> players = new List<object>();
                for (int i = 0; i < 2; i++)
                {
                    Player player = session.Players[i];
                    CustomOpeningHandSelection selection = session.Selections[i];
                    bool canEdit = session.CanEditSlot(requester, i);
                    bool isMe = requesterSlot == i;
                    Dictionary<string, object> playerData = new Dictionary<string, object>();
                    playerData["slot"] = i;
                    playerData["name"] = player.Name;
                    playerData["is_me"] = isMe;
                    playerData["can_edit"] = canEdit && !selection.Ready &&
                        session.State == CustomOpeningHandSessionState.Waiting;
                    playerData["ready"] = selection.Ready;
                    playerData["random"] = selection.Random;
                    if (canEdit || isMe)
                    {
                        DeckInfo deck = session.GetSourceDeck(i);
                        playerData["deck_id"] = deck.Id;
                        playerData["deck_name"] = deck.Name;
                        playerData["main_deck"] = deck.MainDeckCards.GetIds().ToList();
                        playerData["selected"] = new List<int>(selection.Cards);
                    }
                    players.Add(playerData);
                }
                result["players"] = players;
                return result;
            }
        }
    }
}
