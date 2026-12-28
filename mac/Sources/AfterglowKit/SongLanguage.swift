import Foundation

/// Tells which of several versions of a song's lyrics is in the language it is sung in. People also add translations,
/// and versions that spell Hindi, Korean or Japanese in Latin letters.
enum SongLanguage {
    /// Latin letters, but no language that is known here: most likely another alphabet spelled out.
    static let spelled = "spelled", nothing = ""

    /// One version of the lyrics. `away` is how far its length is from the song's, in seconds.
    struct Version { var lrc: String, away: Double, exact = false }

    // Common words that the other languages here, and Hindi or Japanese in Latin letters, hardly use.
    private static let words: [(name: String, common: Set<String>)] = [
        ("english", "the you and my your that it was with this just know when what of are don't it's for we i'm can she they have been will never"),
        ("spanish", "que los las una por para pero como más yo está quiero porque cuando eres tus muy estoy tengo contigo"),
        ("french", "je les des est pas dans pour une que qui c'est j'ai mais sur moi toi nous vous avec"),
        ("german", "ich und die der das nicht ist du ein mit auf mir dich wir mich bist"),
        ("portuguese", "que não você uma pra com mais meu minha eu é quando está estou tudo"),
        ("italian", "che non per una sono come più mio della perché anche questo quando sei"),
        ("dutch", "het een niet van ik je dat voor maar wat mijn jij"),
        ("indonesian", "yang aku kau dan tak dengan untuk dalam ini itu kamu tidak cinta"),
        ("turkish", "bir ve için ben sen gibi bu beni seni değil var yok"),
        ("swedish", "och jag det att inte är du som på mig dig"),
        ("polish", "nie się że jest jak mnie ciebie tylko gdy jestem"),
        ("vietnamese", "không em anh và là của yêu một người trong"),
        ("filipino", "ang ng sa mga ko mo ako ikaw hindi kung"),
    ].map { ($0.0, Set($0.1.split(separator: " ").map(String.init))) }

    private static let scripts: [(ClosedRange<UInt32>, String)] = [
        (0x0370...0x03FF, "greek"), (0x0400...0x052F, "russian"), (0x0530...0x058F, "armenian"), (0x0590...0x05FF, "hebrew"), (0x0600...0x077F, "arabic"),
        (0x0900...0x097F, "hindi"), (0x0980...0x09FF, "bengali"), (0x0A00...0x0A7F, "punjabi"), (0x0A80...0x0AFF, "gujarati"), (0x0B00...0x0B7F, "odia"),
        (0x0B80...0x0BFF, "tamil"), (0x0C00...0x0C7F, "telugu"), (0x0C80...0x0CFF, "kannada"), (0x0D00...0x0D7F, "malayalam"), (0x0D80...0x0DFF, "sinhala"),
        (0x0E00...0x0E7F, "thai"), (0x10A0...0x10FF, "georgian"), (0x1100...0x11FF, "korean"), (0x3040...0x30FF, "japanese"), (0x3130...0x318F, "korean"),
        (0x3400...0x9FFF, "chinese"), (0xAC00...0xD7AF, "korean"), (0xFB50...0xFDFF, "arabic"), (0xFE70...0xFEFF, "arabic"),
    ]
    private static func script(_ s: Unicode.Scalar) -> String? { s.value < 0x0370 ? nil : scripts.first { $0.0.contains(s.value) }?.1 }
    private static func isLetter(_ s: Unicode.Scalar) -> Bool {
        switch s.properties.generalCategory {
        case .uppercaseLetter, .lowercaseLetter, .titlecaseLetter, .modifierLetter, .otherLetter: return true
        default: return false
        }
    }

    /// The language of a text, or its alphabet where many languages share one; `spelled` or `nothing` if it can't be told.
    static func of(_ lrc: String) -> String {
        let text = lrc.replacingOccurrences(of: #"\[[^\]\n]*\]|<\d+:[^>\n]*>"#, with: " ", options: .regularExpression).lowercased().replacingOccurrences(of: "\u{2019}", with: "'")
        var found: [String: Int] = [:], latin = 0, other = 0
        for s in text.unicodeScalars {
            if let name = script(s) { found[name, default: 0] += 1; other += 1 } else if isLetter(s) { latin += 1 }
        }
        if latin + other == 0 { return nothing }
        // Korean and Japanese songs often have English lines too.
        if Double(other) >= 0.3 * Double(latin + other) {
            // Japanese is written with Chinese characters as well, but Chinese never with Japanese ones.
            if Double(found["japanese"] ?? 0) > 0.08 * Double(other) { return "japanese" }
            return found.max { ($0.value, $1.key) < ($1.value, $0.key) }!.key
        }
        let marks = CharacterSet(charactersIn: ",.!?;:\"()-'")
        let all = text.split(whereSeparator: \.isWhitespace).map { $0.trimmingCharacters(in: marks) }.filter { !$0.isEmpty }
        let best = words.map { w in (w.name, all.filter(w.common.contains).count) }.max { $0.1 < $1.1 }!
        return Double(best.1) >= max(1, 0.1 * Double(all.count)) ? best.0 : spelled
    }

    static func isLatin(_ language: String) -> Bool { language == spelled || language == nothing || words.contains { $0.name == language } }

    private static let asked = try! NSRegularExpression(pattern: #"\b(english|spanish|french|german|portuguese|italian|korean|japanese|chinese|mandarin|hindi|punjabi|tamil|telugu|arabic|russian)\s+(ver(sion|\.)?|remix)"#, options: .caseInsensitive)

    /// The version in the song's own language; among several of those the exact match, or the one with the closest length.
    static func pick(_ versions: [Version], title: String, artist: String) -> String? {
        if versions.isEmpty { return nil }
        var kinds: [(name: String, all: [Version])] = []
        for v in versions {
            let name = of(v.lrc)
            if let i = kinds.firstIndex(where: { $0.name == name }) { kinds[i].all.append(v) } else { kinds.append((name, [v])) }
        }
        func rank(_ k: (offset: Int, element: (name: String, all: [Version]))) -> (Int, Int, Int) { (-k.element.all.count, k.element.all.contains(where: \.exact) ? 0 : 1, k.offset) }
        kinds = kinds.enumerated().sorted { rank($0) < rank($1) }.map(\.element)

        func choose() -> [Version] {
            let t = title as NSString
            if let m = asked.firstMatch(in: title, range: NSRange(location: 0, length: t.length)) {
                let name = t.substring(with: m.range(at: 1)).lowercased(), wanted = name == "mandarin" ? "chinese" : name
                if let k = kinds.first(where: { $0.name == wanted }) { return k.all }
            }
            guard let own = kinds.first(where: { !isLatin($0.name) }), let latin = kinds.first(where: { isLatin($0.name) }) else { return kinds[0].all }
            // Nobody spells an English song out in another way, so these letters are only a help for reading.
            if kinds.contains(where: { $0.name == spelled }) { return own.all }
            // One of the two is a translation. The title says which, or else there are more of the original.
            return of(title + " " + artist) == own.name || own.all.count >= latin.all.count ? own.all : latin.all
        }
        return choose().min { ($0.exact ? 0 : 1, $0.away) < ($1.exact ? 0 : 1, $1.away) }?.lrc
    }
}
