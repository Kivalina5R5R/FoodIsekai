namespace FoodIsekaiZ.Audio
{
    // Lunar's lines that play while she is off screen or over her shop bubble, named after the
    // codes in the voice guide (S-01 is MealBreakfast, H-01 is HintGrabFood, and so on).
    public enum LunarVoiceLine
    {
        // S-01 to S-04: the start of each meal and the end of dinner.
        MealBreakfast,
        MealLunch,
        MealDinner,
        MealClosed,
        // P-03 to P-05: the magic card shop.
        ShopPurchased,
        ShopOutOfCoins,
        ShopNothingBought,
        // H-01 to H-07: first-time hints during the meals.
        HintGrabFood,
        HintFollowArrow,
        HintWrongDish,
        HintCollectMoney,
        HintCustomerLeft,
        HintManyOrders,
        HintMoneyPiling,
        // R-01 to R-03: the results screen.
        ResultsTimesUp,
        ResultsStarEmployee,
        ResultsGoodbye
    }
}
