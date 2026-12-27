import Foundation

/// Places that songs mention, and famous landmarks for lines that travel without naming one. No map service is involved.
enum Places {
    struct Mention: Equatable { let label: String, icon: String, named: Bool }

    private static let named = table("""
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
        """)

    private static let landmarks = [
        ("Eiffel Tower", "tower"), ("Golden Gate Bridge", "bridge"), ("Mount Fuji", "mountain"), ("Great Pyramid", "pyramid"), ("Big Ben", "clocktower"),
        ("Taj Mahal", "dome"), ("The Colosseum", "temple"), ("Times Square", "building"), ("Niagara Falls", "wave"), ("Tower Bridge", "bridge"), ("Matterhorn", "mountain"),
        ("Acropolis", "temple"), ("Bondi Beach", "sun"), ("Tokyo Tower", "tower"), ("Hagia Sophia", "dome"), ("Venice Canals", "boat"), ("Route 66", "road"), ("Kilimanjaro", "mountain"),
    ]

    private static let clues = table("""
        house: home, house, homeward, hometown, neighborhood, neighbourhood, doorstep, porch
        car: drive, driving, drove, drives, driven, car, cars, ride, riding, wheels, dashboard, taxi, cab
        road: road, roads, highway, freeway, street, streets, avenue, boulevard, route, miles, mile
        plane: plane, planes, airplane, airport, fly, flying, flight, flights, runway, jet
        train: train, trains, station, railway, railroad, subway, bus
        boat: boat, ship, sail, sailing, harbor, harbour, island, shore, coast, sea
        building: city, cities, town, downtown, uptown, skyline, village, metropolis
        suitcase: travel, traveling, travelling, travelled, traveler, traveller, journey, wander, wandering, suitcase, passport, abroad, world, map, place, places
        """)

    /// What a map card for this line would show, or nil if it goes nowhere.
    /// `turn` chooses the landmark when none is named, so that a song always gets the same ones.
    static func find(_ words: [TimedWord], _ turn: Int) -> Mention? {
        let plain = words.map { trim($0.text) }
        for length in stride(from: min(3, plain.count), through: 1, by: -1) {
            for i in 0...(plain.count - length) {
                let name = plain[i..<(i + length)].joined(separator: " ")
                // Names have capitals, which tells "Phoenix" from "phoenix".
                if name.count > 1, name.first!.isUppercase, let icon = named[name] { return Mention(label: ["LA", "L.A", "L.A."].contains(name) ? "Los Angeles" : name, icon: icon, named: true) }
            }
        }
        for word in plain { if let icon = clues[word.lowercased()] { return Mention(label: landmarks[abs(turn) % landmarks.count].0, icon: icon, named: false) } }
        return nil
    }

    private static func trim(_ s: String) -> String {
        var s = s.replacingOccurrences(of: "\u{2019}", with: "'")
        if let cut = s.range(of: "'s", options: .caseInsensitive), cut.lowerBound > s.startIndex { s = String(s[..<cut.lowerBound]) }
        return s.trimmingCharacters(in: CharacterSet(charactersIn: ",.!?;:\"()\u{201C}\u{201D}'"))
    }

    private static func table(_ text: String) -> [String: String] {
        var all: [String: String] = [:]
        for line in text.split(separator: "\n") {
            guard let colon = line.firstIndex(of: ":") else { continue }
            let icon = line[..<colon].trimmingCharacters(in: .whitespaces)
            for name in line[line.index(after: colon)...].split(separator: ",") { all[name.trimmingCharacters(in: CharacterSet(charactersIn: " ."))] = icon }
        }
        return all
    }
}
