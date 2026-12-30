using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;

namespace YgoMaster
{
    enum CustomOpeningHandMode
    {
        Off = 0,
        EachPlayer = 1,
        HostSetsBoth = 2
    }

    enum CustomOpeningHandSessionState
    {
        Waiting = 0,
        Prepared = 1,
        Fallback = 2
    }

    class CustomOpeningHandSelection
    {
        public bool Ready;
        public bool Random;
        public List<int> Cards = new List<int>();
    }

    static class CustomOpeningHandDeckBuilder
    {
        public static List<int> ValidateSelection(DeckInfo deck, bool random, List<int> cards, out string error)
        {
            error = null;
            if (random)
            {
                return new List<int>();
            }
            if (cards == null || cards.Count != 5)
            {
                error = "Select exactly five cards.";
                return null;
            }

            Dictionary<int, int> available = deck.MainDeckCards.ToDictionaryCount()
                .ToDictionary(x => x.Key, x => x.Value.Values.Sum());
            Dictionary<int, int> used = new Dictionary<int, int>();
            foreach (int cardId in cards)
            {
                int count;
                used.TryGetValue(cardId, out count);
                used[cardId] = ++count;
                if (!available.ContainsKey(cardId) || count > available[cardId])
                {
                    error = "Card " + cardId + " is not available enough times in this deck.";
                    return null;
                }
            }
            return new List<int>(cards);
        }

        public static DeckInfo BuildDeck(DeckInfo source, List<int> selectedCards, bool random)
        {
            List<KeyValuePair<int, CardStyleRarity>> remaining = new List<KeyValuePair<int, CardStyleRarity>>(
                source.MainDeckCards.GetCollection());
            List<KeyValuePair<int, CardStyleRarity>> ordered =
                new List<KeyValuePair<int, CardStyleRarity>>(remaining.Count);

            if (!random)
            {
                foreach (int cardId in selectedCards)
                {
                    int index = remaining.FindIndex(x => x.Key == cardId);
                    if (index >= 0)
                    {
                        ordered.Add(remaining[index]);
                        remaining.RemoveAt(index);
                    }
                }
            }

            byte[] seedBytes = new byte[4];
            using (RNGCryptoServiceProvider crypto = new RNGCryptoServiceProvider())
            {
                crypto.GetBytes(seedBytes);
            }
            Random rng = new Random(BitConverter.ToInt32(seedBytes, 0));
            ordered.AddRange(Utils.Shuffle(rng, remaining));

            DeckInfo result = CopyDeck(source);
            result.MainDeckCards.Clear();
            foreach (KeyValuePair<int, CardStyleRarity> card in ordered)
            {
                result.MainDeckCards.Add(card.Key, card.Value);
            }
            return result;
        }

        public static DeckInfo CopyDeck(DeckInfo source)
        {
            DeckInfo result = new DeckInfo();
            result.CopyFrom(source);
            return result;
        }
    }

    class CustomOpeningHandSession
    {
        public readonly object SyncRoot = new object();
        public readonly long Generation;
        public readonly CustomOpeningHandMode Mode;
        public readonly DateTime DeadlineUtc;
        public readonly Player[] Players;
        public readonly int HostSlot;
        public readonly CustomOpeningHandSelection[] Selections =
        {
            new CustomOpeningHandSelection(),
            new CustomOpeningHandSelection()
        };

        DeckInfo[] sourceDecks;
        DeckInfo[] finalDecks;
        CustomOpeningHandSessionState state;
        bool duelStarting;

        public CustomOpeningHandSessionState State
        {
            get
            {
                lock (SyncRoot)
                {
                    return state;
                }
            }
        }

        public bool DuelStarting
        {
            get
            {
                lock (SyncRoot)
                {
                    return duelStarting;
                }
            }
        }

        public CustomOpeningHandSession(long generation, CustomOpeningHandMode mode, Player[] players, int hostSlot,
            DeckInfo[] decks, TimeSpan timeout)
        {
            Generation = generation;
            Mode = mode;
            Players = new Player[] { players[0], players[1] };
            HostSlot = hostSlot;
            DeadlineUtc = DateTime.UtcNow + timeout;
            sourceDecks = new DeckInfo[]
            {
                CopyDeck(decks[0]),
                CopyDeck(decks[1])
            };
        }

        public int GetPlayerSlot(Player player)
        {
            if (Players[0] == player)
            {
                return 0;
            }
            if (Players[1] == player)
            {
                return 1;
            }
            return -1;
        }

        public bool CanEditSlot(Player player, int slot)
        {
            int callerSlot = GetPlayerSlot(player);
            if (callerSlot < 0 || slot < 0 || slot > 1)
            {
                return false;
            }
            return Mode == CustomOpeningHandMode.HostSetsBoth ? callerSlot == HostSlot : callerSlot == slot;
        }

        public DeckInfo GetSourceDeck(int slot)
        {
            lock (SyncRoot)
            {
                return sourceDecks[slot];
            }
        }

        public bool SetSelection(Player player, int slot, bool random, List<int> cards, out string error)
        {
            error = null;
            lock (SyncRoot)
            {
                if (!CanEditSlot(player, slot))
                {
                    error = "You do not control this player's opening hand.";
                    return false;
                }
                if (state != CustomOpeningHandSessionState.Waiting)
                {
                    error = "The opening hands have already been locked.";
                    return false;
                }
                if (DateTime.UtcNow >= DeadlineUtc)
                {
                    error = "The opening hand setup timed out.";
                    return false;
                }

                List<int> validated = CustomOpeningHandDeckBuilder.ValidateSelection(sourceDecks[slot], random, cards, out error);
                if (validated == null)
                {
                    return false;
                }

                CustomOpeningHandSelection selection = Selections[slot];
                selection.Random = random;
                selection.Cards = validated;
                selection.Ready = true;

                if (Selections[0].Ready && Selections[1].Ready)
                {
                    PrepareDecks();
                }
                return true;
            }
        }

        public bool FinalizeAfterTimeout()
        {
            lock (SyncRoot)
            {
                if (state != CustomOpeningHandSessionState.Waiting)
                {
                    return state == CustomOpeningHandSessionState.Prepared;
                }
                if (DateTime.UtcNow < DeadlineUtc)
                {
                    return false;
                }

                finalDecks = new DeckInfo[]
                {
                    CustomOpeningHandDeckBuilder.CopyDeck(sourceDecks[0]),
                    CustomOpeningHandDeckBuilder.CopyDeck(sourceDecks[1])
                };
                state = CustomOpeningHandSessionState.Fallback;
                return false;
            }
        }

        public DeckInfo[] GetDuelDecks(bool markStarting, out bool decksWerePrepared)
        {
            lock (SyncRoot)
            {
                if (state == CustomOpeningHandSessionState.Waiting)
                {
                    FinalizeAfterTimeout();
                }
                if (finalDecks == null)
                {
                    decksWerePrepared = false;
                    return new DeckInfo[]
                    {
                        CustomOpeningHandDeckBuilder.CopyDeck(sourceDecks[0]),
                        CustomOpeningHandDeckBuilder.CopyDeck(sourceDecks[1])
                    };
                }

                if (markStarting)
                {
                    duelStarting = true;
                }
                decksWerePrepared = state == CustomOpeningHandSessionState.Prepared;
                return new DeckInfo[]
                {
                    CustomOpeningHandDeckBuilder.CopyDeck(finalDecks[0]),
                    CustomOpeningHandDeckBuilder.CopyDeck(finalDecks[1])
                };
            }
        }

        void PrepareDecks()
        {
            finalDecks = new DeckInfo[2];
            for (int i = 0; i < finalDecks.Length; i++)
            {
                finalDecks[i] = CustomOpeningHandDeckBuilder.BuildDeck(
                    sourceDecks[i], Selections[i].Cards, Selections[i].Random);
            }
            state = CustomOpeningHandSessionState.Prepared;
        }

        static DeckInfo CopyDeck(DeckInfo source)
        {
            return CustomOpeningHandDeckBuilder.CopyDeck(source);
        }
    }
}
