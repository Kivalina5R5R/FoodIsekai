using System;
using System.Collections.Generic;

namespace FoodIsekaiZ.Gameplay
{
    // Owns one shop's offers and commits successful purchases to the shared game progression.
    public sealed class PerkShopSession
    {
        private const int MaximumFoodScoreOffers = 2;
        private readonly IPerkWallet wallet;
        private readonly Random random;
        private readonly IPerkProgression progression;
        private readonly List<PerkOffer> offers = new List<PerkOffer>();
        private readonly List<PerkPurchase> purchases = new List<PerkPurchase>();
        private readonly HashSet<string> purchasedOffers = new HashSet<string>();
        private bool bigShop;
        private int beforeWave;
        private int foodScoreOfferCount;

        public IReadOnlyList<PerkOffer> Offers => offers.AsReadOnly();
        public IReadOnlyList<PerkPurchase> Purchases => purchases.AsReadOnly();
        public bool IsOpen { get; private set; }
        public bool IsLocked => bigShop && purchasedOffers.Count > 0;

        public PerkShopSession(IPerkWallet wallet, Random random, IPerkProgression progression = null)
        {
            this.wallet = wallet ?? throw new ArgumentNullException(nameof(wallet));
            this.random = random ?? throw new ArgumentNullException(nameof(random));
            this.progression = progression;
        }

        // A non-empty selection is exclusive. Null or an empty selection uses normal random offers.
        // Purchase eligibility and the food-score offer limit apply in both modes.
        public void Open(IEnumerable<PerkOffer> pool, bool big, int nextWave,
            IEnumerable<string> preferredIds = null)
        {
            Close();
            offers.Clear();
            foodScoreOfferCount = 0;
            purchasedOffers.Clear();
            bigShop = big;
            beforeWave = nextWave;
            var candidates = new List<PerkOffer>();
            var ids = new HashSet<string>();
            foreach (PerkOffer offer in pool)
                if (offer != null && ids.Add(offer.Id) && (progression == null || progression.CanPurchase(offer.Id)))
                    candidates.Add(offer);
            if (preferredIds != null)
            {
                bool hasSelection = false;
                foreach (string id in preferredIds)
                {
                    hasSelection = true;
                    if (offers.Count == 4) break;
                    int index = candidates.FindIndex(candidate => candidate.Id == id);
                    if (index < 0) continue;
                    TryAddOffer(candidates[index]);
                    candidates.RemoveAt(index);
                }
                if (hasSelection)
                {
                    IsOpen = true;
                    return;
                }
            }
            for (int i = candidates.Count - 1; i >= 0 && offers.Count < 4; i--)
            {
                if (progression == null || !progression.IsGuaranteedOffer(candidates[i].Id, nextWave)) continue;
                TryAddOffer(candidates[i]);
                candidates.RemoveAt(i);
            }
            while (offers.Count < 4 && candidates.Count > 0)
            {
                int index = random.Next(candidates.Count);
                TryAddOffer(candidates[index]);
                candidates.RemoveAt(index);
            }
            IsOpen = true;
        }

        private void TryAddOffer(PerkOffer offer)
        {
            bool isFoodScore = false;
            foreach (PerkDefinition definition in PerkDefinitions.All)
            {
                if (definition.Id != offer.Id) continue;
                isFoodScore = definition.Effect == PerkEffect.FoodScore;
                break;
            }

            if (isFoodScore && foodScoreOfferCount >= MaximumFoodScoreOffers) return;
            offers.Add(offer);
            if (isFoodScore) foodScoreOfferCount++;
        }

        public bool IsPurchased(int index) => index >= 0 && index < offers.Count &&
            purchasedOffers.Contains(offers[index].Id);

        public bool CanBuy(int index) => IsOpen && !IsLocked && index >= 0 && index < offers.Count &&
            !IsPurchased(index) && wallet.Balance >= offers[index].Price &&
            (progression == null || progression.CanPurchase(offers[index].Id));

        // An offer still for sale that only the team's balance rules out.
        public bool IsShortOfCoins(int index) => !IsLocked && index >= 0 && index < offers.Count &&
            !IsPurchased(index) && wallet.Balance < offers[index].Price;

        public bool HasAffordableOffer
        {
            get
            {
                for (int i = 0; i < offers.Count; i++)
                    if (CanBuy(i)) return true;
                return false;
            }
        }

        // False once every pick this shop allows has been made.
        public bool HasUnboughtOffer => !IsLocked && purchasedOffers.Count < offers.Count;

        public bool TryBuy(int index, int playerId)
        {
            if (playerId <= 0 || !CanBuy(index)) return false;
            PerkOffer offer = offers[index];
            if (!wallet.TrySpend(offer.Price)) return false;
            purchasedOffers.Add(offer.Id);
            var purchase = new PerkPurchase(offer, playerId, beforeWave);
            progression?.RecordPurchase(purchase);
            purchases.Add(purchase);
            return true;
        }

        public void Close() => IsOpen = false;
    }
}
