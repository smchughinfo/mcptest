using Microsoft.EntityFrameworkCore;
using Platform.Data;
using Platform.Domain;

namespace Platform.Startup;

public static class CatalogSeeder
{
    /// <summary>
    /// Seeds the catalog: the original six cruises, plus deliberately awkward offers that the rules will have to cope with
    /// (a bundle containing a cruise, label variants, a mislabeled offer) and some plain controls.
    /// </summary>
    public static async Task SeedCatalogAsync(this PlatformDb db)
    {
        if (await db.Offers.AnyAsync()) return;

        static Offer O(string id, string name, string dest, string category, int price, int nights, string[] components, string[] stops, params string[] tags) => new()
        {
            Id = id, Name = name, Destination = dest, Category = category, PricePerPerson = price, Nights = nights,
            Components = components.Select(c => new OfferComponent { ComponentType = c }).ToList(),
            Tags = tags.Select(t => new OfferTag { Tag = t }).ToList(),
            Locations = stops.Select(l => new OfferLocation { Location = l }).ToList(),
        };

        db.Offers.AddRange(
            // the original six: plain, correctly labeled cruises
            O("cr-001", "Alaska Inside Passage",        "Alaska",        "cruise", 1450, 7,  ["cruise"], ["Juneau", "Ketchikan"]),
            O("cr-002", "Glacier Bay Explorer",         "Alaska",        "cruise", 2100, 10, ["cruise"], ["Glacier Bay", "Juneau"]),
            O("cr-003", "Eastern Caribbean Getaway",    "Caribbean",     "cruise", 899,  7,  ["cruise"], ["Nassau", "Jamaica"], "kids-club"),
            O("cr-004", "Western Caribbean Sampler",    "Caribbean",     "cruise", 749,  5,  ["cruise"], ["Cozumel", "Jamaica"], "free-cancellation"),
            O("cr-005", "Mediterranean Highlights",     "Mediterranean", "cruise", 1899, 10, ["cruise"], ["Italy", "Santorini"]),
            O("cr-006", "Norwegian Fjords",             "Europe",        "cruise", 1650, 8,  ["cruise"], ["Norway"], "adults-only"),
            // awkward: label variants of "cruise"
            O("cr-007", "Rhine River Voyage",           "Germany",       "river-cruise", 2350, 8, ["cruise"], ["Germany"]),
            O("cr-008", "Greek Islands by Sea",         "Greece",        "cruises",      1790, 7, ["cruise"], ["Santorini", "Mykonos"]),
            // awkward: a bundle. Flight + hotel + cruise, but labeled "package"
            O("pk-001", "Bahamas Cruise & Stay",        "Bahamas",       "package", 1299, 9, ["flight", "hotel", "cruise"], ["Miami", "Nassau"]),
            // awkward: mislabeled. Sold as a "resort" but the trip is actually an island-hopping cruise
            O("rs-003", "Aegean Island Escape",         "Greece",        "resort",  1560, 7, ["hotel", "cruise"], ["Mykonos", "Santorini"], "adults-only"),
            // controls: nothing cruise-like about these
            O("rs-001", "Riviera Maya All-Inclusive",   "Mexico",        "resort",  1180, 7, ["flight", "hotel"], ["Riviera Maya"], "all-inclusive", "kids-club"),
            O("sk-001", "Alps Ski Week",                "Switzerland",   "ski",     2300, 7, ["flight", "hotel", "activity"], ["Zermatt"], "kids-club"),
            O("ct-001", "Lisbon City Break",            "Portugal",      "city-break", 640, 4, ["flight", "hotel"], ["Lisbon"], "free-cancellation"),
            O("pk-002", "Hawaii Fly-Drive & Stay",      "USA",           "package", 1750, 8, ["flight", "hotel", "car"], ["Maui"], "free-cancellation", "kids-club"),
            // Canadian controls, so that a request for Canada has a real choice: Niagara Falls (the town with local event data, including a fan convention in
            // December) must not be the only thing to offer there. The labels are ones no demo member has booked, so none of these changes a generic search. No cruises.
            O("ct-002", "Niagara Falls Winter Escape",  "Canada",        "short-break", 690, 3, ["flight", "hotel", "activity"], ["Niagara Falls"], "free-cancellation", "kids-club"),
            O("ct-003", "Quebec Winter Carnival Weekend", "Canada",      "short-break", 620, 3, ["flight", "hotel"], ["Quebec City"], "free-cancellation"),
            O("ct-004", "Pacific Coast Getaway",        "Canada",        "short-break", 780, 4, ["flight", "hotel"], ["Vancouver"], "kids-club"),
            O("tr-001", "Canadian Rockies by Rail",     "Canada",        "tour",       1480, 7, ["flight", "hotel", "activity"], ["Banff", "Vancouver"], "free-cancellation"));
        await db.SaveChangesAsync();
    }
}
