using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;
using YgoMaster;

namespace YgoMasterClient
{
    static class OpeningHandDeckEditMode
    {
        const int TemporaryDeckId = 99999998;

        static bool active;
        static int deckSlot;
        static DeckInfo temporaryDeck;
        static List<int> selectedCards;
        static Action<int, List<int>> onConfirmed;

        public static bool IsActive
        {
            get { return active; }
        }

        public static void Open(DeckInfo deck, int slot, IEnumerable<int> currentCards, Action<int, List<int>> callback)
        {
            Cleanup();
            active = true;
            deckSlot = slot;
            selectedCards = currentCards != null ? new List<int>(currentCards) : new List<int>();
            onConfirmed = callback;

            temporaryDeck = new DeckInfo();
            temporaryDeck.CopyFrom(deck);
            temporaryDeck.Id = TemporaryDeckId;
            temporaryDeck.Name = "起手选择";
            temporaryDeck.File = null;
            SanitizeSelectedCards();
            BuildInitialDisplayDeck();

            Dictionary<string, object> temporaryData = new Dictionary<string, object>()
            {
                {
                    "DeckList", new Dictionary<string, object>()
                    {
                        { TemporaryDeckId.ToString(), temporaryDeck.ToDictionary() }
                    }
                },
                {
                    "Deck", new Dictionary<string, object>()
                    {
                        {
                            "list", new Dictionary<string, object>()
                            {
                                { TemporaryDeckId.ToString(), temporaryDeck.ToDictionaryEx() }
                            }
                        }
                    }
                }
            };
            YgomSystem.Utility.ClientWork.UpdateJson(MiniJSON.Json.Serialize(temporaryData));

            IntPtr manager = YgomGame.Menu.ContentViewControllerManager.GetManager();
            YgomSystem.UI.ViewControllerManager.PushChildViewController(manager, "DeckEdit/DeckEdit",
                new Dictionary<string, object>()
                {
                    { "DeckName", TemporaryDeckId },
                    { "RegulationID", temporaryDeck.RegulationId }
                });
        }

        public static void OnViewInitialized(IntPtr controller)
        {
            if (active)
            {
                UpdateBanner();
            }
        }

        public static void OnViewClosed()
        {
            if (active)
            {
                Cleanup();
            }
        }

        public static void HandleMainDeckCardClick(int cardId, int styleRarity)
        {
            if (!active || selectedCards.Count >= 5)
            {
                return;
            }
            CardStyleRarity style = (CardStyleRarity)styleRarity;
            if (!RemoveCardByIdAndPreferredStyle(temporaryDeck.MainDeckCards, cardId, style))
            {
                return;
            }
            selectedCards.Add(cardId);
            temporaryDeck.ExtraDeckCards.Add(cardId, style);
            IntPtr controller = YgomGame.DeckEditViewController2.CurrentController;
            if (controller != IntPtr.Zero)
            {
                YgomGame.DeckEditViewController2.MoveOpeningHandCard(controller, cardId, style, true);
            }
            UpdateBanner();
        }

        public static void HandleOpeningHandCardClick(int cardId, int styleRarity)
        {
            if (!active)
            {
                return;
            }
            CardStyleRarity style = (CardStyleRarity)styleRarity;
            if (!RemoveCardByIdAndPreferredStyle(temporaryDeck.ExtraDeckCards, cardId, style))
            {
                return;
            }
            int index = selectedCards.LastIndexOf(cardId);
            if (index >= 0)
            {
                selectedCards.RemoveAt(index);
            }
            temporaryDeck.MainDeckCards.Add(cardId, style);
            IntPtr controller = YgomGame.DeckEditViewController2.CurrentController;
            if (controller != IntPtr.Zero)
            {
                YgomGame.DeckEditViewController2.MoveOpeningHandCard(controller, cardId, style, false);
            }
            UpdateBanner();
        }

        static bool RemoveCardByIdAndPreferredStyle(CardCollection collection, int cardId,
            CardStyleRarity preferredStyle)
        {
            if (collection.Remove(cardId, preferredStyle))
            {
                return true;
            }
            List<KeyValuePair<int, CardStyleRarity>> cards = collection.GetCollection();
            for (int i = 0; i < cards.Count; i++)
            {
                if (cards[i].Key == cardId)
                {
                    cards.RemoveAt(i);
                    return true;
                }
            }
            return false;
        }

        public static void Confirm()
        {
            if (!active)
            {
                return;
            }
            if (selectedCards.Count != 5)
            {
                MessageBox.Show("请点击选择正好五张起手卡。");
                return;
            }
            List<int> result = new List<int>(selectedCards);
            Action<int, List<int>> callback = onConfirmed;
            int slot = deckSlot;
            try
            {
                if (callback != null)
                {
                    callback(slot, result);
                }
            }
            finally
            {
                YgomGame.DeckEditViewController2.PopViewController();
                Cleanup();
            }
        }

        static void BuildInitialDisplayDeck()
        {
            temporaryDeck.ExtraDeckCards.Clear();
            foreach (int cardId in selectedCards)
            {
                List<KeyValuePair<int, CardStyleRarity>> cards =
                    temporaryDeck.MainDeckCards.GetCollection();
                for (int i = 0; i < cards.Count; i++)
                {
                    if (cards[i].Key == cardId)
                    {
                        temporaryDeck.ExtraDeckCards.Add(cards[i].Key, cards[i].Value);
                        cards.RemoveAt(i);
                        break;
                    }
                }
            }
        }

        static void SanitizeSelectedCards()
        {
            List<int> original = selectedCards ?? new List<int>();
            selectedCards = new List<int>();
            Dictionary<int, int> available = temporaryDeck.MainDeckCards.ToDictionaryCount()
                .ToDictionary(x => x.Key, x => x.Value.Values.Sum());
            foreach (int cardId in original)
            {
                if (selectedCards.Count >= 5)
                {
                    break;
                }
                int count;
                available.TryGetValue(cardId, out count);
                if (count <= 0)
                {
                    continue;
                }
                selectedCards.Add(cardId);
                available[cardId] = count - 1;
            }
        }

        static void UpdateBanner()
        {
            YgomGame.DeckEditViewController2.ConfigureOpeningHandMode();
        }

        static void Cleanup()
        {
            active = false;
            onConfirmed = null;
            temporaryDeck = null;
            selectedCards = null;
            try
            {
                YgomSystem.Utility.ClientWork.DeleteByJsonPath("DeckList." + TemporaryDeckId);
                YgomSystem.Utility.ClientWork.DeleteByJsonPath("Deck.list." + TemporaryDeckId);
            }
            catch
            {
            }
        }
    }
}
