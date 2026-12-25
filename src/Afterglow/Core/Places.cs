namespace Afterglow.Core;

/// <summary>Places that songs mention, and famous landmarks for lines that travel without naming one. No map service is involved.</summary>
public static class Places
{
    public sealed record Mention(string Label, string Icon, bool Named);

    static readonly Dictionary<string, string> Named = Table("""
        tower: Paris, Tokyo, Toronto, Seattle, Berlin, Shanghai, Dubai, Kuala Lumpur
        building: New York, New York City, Manhattan, Brooklyn, Queens, Harlem, Chicago, Detroit, Boston, Atlanta, Houston, Dallas, Philadelphia, Washington, Minneapolis, Baltimore, Cleveland, Pittsburgh, Singapore, Hong Kong, Seoul, Sao Paulo, Johannesburg, Nairobi, Lagos, Mumbai, Delhi, Karachi, Manila, Jakarta, Bangkok, Frankfurt, Warsaw, Manchester, Birmingham, Tottenham, Compton
        clocktower: London, Prague
        bridge: San Francisco, Brooklyn Bridge, Golden Gate, Budapest, Sydney, Istanbul, Copenhagen, Stockholm
        temple: Rome, Athens, Greece, Kyoto, Angkor
        dome: India, Agra, Florence, Moscow, Jerusalem, Vatican, Marrakesh, Morocco
        pyramid: Egypt, Cairo, Giza
        mountain: Colorado, Denver, Switzerland, Austria, Nepal, Everest, Kilimanjaro, Alaska, Montana, Wyoming, Utah, Norway, Iceland, Scotland, Peru, Kashmir, Tennessee, West Virginia, Appalachia, Mount Fuji
        wave: Malibu, Santa Monica, Venice Beach, Hawaii, Honolulu, Waikiki, Jamaica, Kingston, Barbados, Bermuda, Bahamas, Cuba, Havana, Trinidad, Puerto Rico, Ibiza, Bali, Maldives, Rio, Rio de Janeiro, Copacabana, Ipanema, Bondi Beach, Barcelona, Lisbon, Venice, Naples, Capri, Monaco, Marseille, Miami, Cape Town, Zanzibar
        sun: California, Florida, Los Angeles, L.A., LA, Hollywood, Beverly Hills, San Diego, Oakland, Arizona, Phoenix, Nevada, Las Vegas, Vegas, Reno, New Mexico, Mexico, Acapulco, Tijuana, Texas, Austin, Spain, Madrid, Africa, Kenya, Ghana, Senegal, Brazil, Colombia, Argentina, Buenos Aires, Australia, Melbourne
        note: Nashville, Memphis, New Orleans, Vienna, Liverpool, Dublin, Woodstock
        road: Route 66, Ohio, Kentucky, Alabama, Georgia, Carolina, North Carolina, South Carolina, Virginia, Oklahoma, Kansas, Kansas City, Nebraska, Missouri, St. Louis, Louisiana, Mississippi, Tulsa, Amarillo, El Paso, Abilene, Santa Fe, Salt Lake City, Jersey, New Jersey, Pennsylvania, Michigan, Wisconsin, Minnesota, Massachusetts, Vermont, Maine, Idaho, Oregon, Portland, Canada, Montreal, Vancouver, Ireland, England, France, Germany, Italy, Russia, Siberia, China, Beijing, Japan, Osaka, Korea, Vietnam, Saigon, Amsterdam, Hamburg, Munich, Brussels, Milan, Geneva, Belfast, Glasgow, Edinburgh, Bristol, Timbuktu, Katmandu, Kathmandu, Babylon, Bethlehem
        """);

    static readonly (string Name, string Icon)[] Landmarks =
    [
        ("Eiffel Tower", "tower"), ("Golden Gate Bridge", "bridge"), ("Mount Fuji", "mountain"), ("Great Pyramid", "pyramid"), ("Big Ben", "clocktower"),
        ("Taj Mahal", "dome"), ("The Colosseum", "temple"), ("Times Square", "building"), ("Niagara Falls", "wave"), ("Tower Bridge", "bridge"), ("Matterhorn", "mountain"),
        ("Acropolis", "temple"), ("Bondi Beach", "sun"), ("Tokyo Tower", "tower"), ("Hagia Sophia", "dome"), ("Venice Canals", "boat"), ("Route 66", "road"), ("Kilimanjaro", "mountain"),
    ];

    static readonly Dictionary<string, string> Clues = Table("""
        house: home, house, homeward, hometown, neighborhood, neighbourhood, doorstep, porch
        car: drive, driving, drove, drives, driven, car, cars, ride, riding, wheels, dashboard, taxi, cab
        road: road, roads, highway, freeway, street, streets, avenue, boulevard, route, miles, mile
        plane: plane, planes, airplane, airport, fly, flying, flight, flights, runway, jet
        train: train, trains, station, railway, railroad, subway, bus
        boat: boat, ship, sail, sailing, harbor, harbour, island, shore, coast, sea
        building: city, cities, town, downtown, uptown, skyline, village, metropolis
        suitcase: travel, traveling, travelling, travelled, traveler, traveller, journey, wander, wandering, suitcase, passport, abroad, world, map, place, places
        """);

    /// <summary>What a map card for this line would show, or null if it goes nowhere.</summary>
    /// <param name="turn">Chooses the landmark when none is named, so that a song always gets the same ones.</param>
    public static Mention? In(IReadOnlyList<TimedWord> words, int turn)
    {
        var plain = words.Select(w => Trim(w.Text)).ToList();
        for (int length = 3; length >= 1; length--)
            for (int i = 0; i + length <= plain.Count; i++)
            {
                string name = string.Join(' ', plain.Skip(i).Take(length));
                // Names have capitals, which tells "Phoenix" from "phoenix".
                if (name.Length > 1 && char.IsUpper(name[0]) && Named.TryGetValue(name, out var icon)) return new(name is "LA" or "L.A" or "L.A." ? "Los Angeles" : name, icon, true);
            }
        foreach (var word in plain)
            if (Clues.TryGetValue(word.ToLowerInvariant(), out var icon))
            {
                var mark = Landmarks[(int)((uint)turn % Landmarks.Length)];
                return new(mark.Name, icon, false);
            }
        return null;
    }

    static string Trim(string s)
    {
        s = s.Replace('\u2019', '\'');
        int cut = s.IndexOf("'s", StringComparison.OrdinalIgnoreCase);
        if (cut > 0) s = s[..cut];
        return s.Trim(',', '.', '!', '?', ';', ':', '"', '(', ')', '\u201C', '\u201D', '\'');
    }

    static Dictionary<string, string> Table(string text)
    {
        var all = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var line in text.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            int colon = line.IndexOf(':');
            foreach (var name in line[(colon + 1)..].Split(',', StringSplitOptions.TrimEntries)) all[name.Trim('.')] = line[..colon];
        }
        return all;
    }
}
