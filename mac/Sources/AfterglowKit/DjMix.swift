import AppKit

enum MixKind: String, Codable, CaseIterable { case both, songs, mashups }

/// A language to choose songs from: artists who sing in it, and the words under which its mashups are found.
struct DjLanguage {
    let name: String, singers: [String], words: [String]
    init(_ name: String, _ singers: String, _ words: String) { self.name = name; self.singers = singers.components(separatedBy: ", "); self.words = words.components(separatedBy: ", ") }

    static let all: [DjLanguage] = [
        DjLanguage("Hindi", "Arijit Singh, Shreya Ghoshal, Pritam, Atif Aslam, Neha Kakkar, Badshah, KK, Sonu Nigam, Jubin Nautiyal, Vishal-Shekhar, Mohit Chauhan, Sunidhi Chauhan", "bollywood mashup, hindi mashup, hindi love mashup, 90s bollywood mashup, bollywood megamix"),
        DjLanguage("Punjabi", "Diljit Dosanjh, AP Dhillon, Karan Aujla, Sidhu Moose Wala, Guru Randhawa, Ammy Virk, Jasmine Sandlas, Jassie Gill, B Praak, Shubh", "punjabi mashup, bhangra mashup, punjabi megamix"),
        DjLanguage("Tamil", "Anirudh Ravichander, A.R. Rahman, Sid Sriram, Harris Jayaraj, Yuvan Shankar Raja, Ilaiyaraaja, Dhanush, Santhosh Narayanan, G. V. Prakash", "tamil mashup, kollywood mashup, tamil medley"),
        DjLanguage("Telugu", "Devi Sri Prasad, Thaman S, Sid Sriram, M.M. Keeravani, Mani Sharma, Anurag Kulkarni, Mangli, Ram Miriyala", "telugu mashup, tollywood mashup, telugu medley"),
        DjLanguage("Malayalam", "Vineeth Sreenivasan, K. S. Harisankar, Sushin Shyam, Hesham Abdul Wahab, Gopi Sundar, Shaan Rahman, K. J. Yesudas, Vidhu Prathap", "malayalam mashup, malayalam medley"),
        DjLanguage("Kannada", "Vijay Prakash, Arjun Janya, Sanjith Hegde, V. Harikrishna, Charan Raj, B. Ajaneesh Loknath, Raghu Dixit", "kannada mashup, kannada medley"),
        DjLanguage("Bengali", "Anupam Roy, Rupam Islam, Fossils, Nachiketa Chakraborty, Iman Chakraborty, Shironamhin, Tahsan, Habib Wahid", "bengali mashup, bangla mashup"),
        DjLanguage("Marathi", "Ajay-Atul, Avadhoot Gupte, Swapnil Bandodkar, Vaishali Samant, Adarsh Shinde, Mahesh Kale", "marathi mashup, marathi nonstop"),
        DjLanguage("Gujarati", "Aditya Gadhvi, Kinjal Dave, Geeta Rabari, Osman Mir, Parthiv Gohil, Jigardan Gadhavi", "gujarati mashup, garba nonstop, gujarati medley"),
        DjLanguage("Urdu", "Nusrat Fateh Ali Khan, Rahat Fateh Ali Khan, Ali Zafar, Ali Sethi, Abida Parveen, Junoon, Strings, Young Stunners, Hasan Raheem", "urdu mashup, qawwali mashup, pakistani mashup"),
        DjLanguage("English", "The Weeknd, Dua Lipa, Taylor Swift, Bruno Mars, Coldplay, Rihanna, Ed Sheeran, Imagine Dragons, Billie Eilish, Queen, Michael Jackson, Calvin Harris", "pop mashup, mashup, party mashup, dance megamix, 80s medley"),
        DjLanguage("Spanish", "Bad Bunny, Shakira, KAROL G, J Balvin, Rosal\u{00ED}a, Juanes, Man\u{00E1}, Enrique Iglesias, Feid, Rauw Alejandro, Luis Miguel", "mashup latino, reggaeton mashup, latin megamix, popurri"),
        DjLanguage("Portuguese", "Anitta, Marisa Monte, Jorge Ben Jor, Ivete Sangalo, Seu Jorge, Luan Santana, Tim Maia, IZA, Matu\u{00EA}", "funk mashup brasil, sertanejo medley, mashup brasileiro, pagode pot-pourri"),
        DjLanguage("French", "Stromae, Ang\u{00E8}le, Aya Nakamura, Indila, GIMS, Zaz, Orelsan, Christine and the Queens, Edith Piaf", "french mashup, mashup fran\u{00E7}ais, medley fran\u{00E7}ais"),
        DjLanguage("German", "Apache 207, Nena, AnnenMayKantereit, Peter Fox, Mark Forster, Helene Fischer, Sarah Connor, Die \u{00C4}rzte, CRO", "deutsch mashup, schlager medley, deutsch megamix"),
        DjLanguage("Italian", "M\u{00E5}neskin, Laura Pausini, Eros Ramazzotti, Annalisa, Mahmood, Jovanotti, Ultimo, Elodie, Tiziano Ferro", "italian mashup, italo disco megamix, medley italiano"),
        DjLanguage("Turkish", "Tarkan, Sezen Aksu, Mabel Matiz, Sertab Erener, Edis, Hadise, Duman, Mor ve \u{00D6}tesi, Sefo", "turkish mashup, t\u{00FC}rk\u{00E7}e mashup, turkish megamix"),
        DjLanguage("Arabic", "Amr Diab, Nancy Ajram, Fairuz, Elissa, Mohamed Hamaki, Saad Lamjarred, Sherine, Cairokee, Wegz, Balqees", "arabic mashup, arabic medley, arabic megamix"),
        DjLanguage("Persian", "Ebi, Googoosh, Mohsen Yeganeh, Shadmehr Aghili, Sirvan Khosravi, Hayedeh, Arash", "persian mashup, persian megamix, iranian medley"),
        DjLanguage("Korean", "BTS, BLACKPINK, IU, NewJeans, Stray Kids, TWICE, SEVENTEEN, aespa, EXO, BIGBANG, ZICO", "kpop mashup, k-pop mashup, kpop megamix"),
        DjLanguage("Japanese", "YOASOBI, Kenshi Yonezu, Ado, Official HIGE DANdism, Aimyon, LiSA, Fujii Kaze, RADWIMPS, Hikaru Utada, King Gnu", "anime mashup, jpop mashup, j-pop medley"),
        DjLanguage("Chinese", "Jay Chou, Eason Chan, G.E.M., JJ Lin, Mayday, Teresa Teng, Jolin Tsai, Joker Xue", "mandopop mashup, chinese mashup, cantopop medley"),
        DjLanguage("Indonesian", "Tulus, Raisa, NOAH, Sheila On 7, Afgan, Isyana Sarasvati, Dewa 19, Mahalini", "indonesia mashup, dangdut nonstop, indonesia medley"),
        DjLanguage("Filipino", "SB19, Ben&Ben, BINI, Eraserheads, Moira Dela Torre, December Avenue, Sarah Geronimo", "opm mashup, opm medley"),
        DjLanguage("Russian", "Zemfira, Kino, Monetochka, Zivert, Miyagi & Andy Panda, Polina Gagarina, Molchat Doma", "russian mashup, russian megamix"),
        DjLanguage("Swahili", "Diamond Platnumz, Sauti Sol, Zuchu, Harmonize, Rayvanny, Ali Kiba, Nandy", "bongo flava mashup, bongo mix, east africa mashup"),
    ]
}

/// Whether a song that Spotify found really is in the language it was looked for in. Spotify doesn't say what language a song has, so this
/// goes by what its title and its artists give away.
enum Tongue {
    private static let marks: [String: String] = [
        "Hindi": #"hindi|bollywood|filmi|desi|indian?|bharat|arijit|atif|badshah|honey singh|jubin|tum|tera|tere|teri|mera|mere|meri|dil|ishq|pyaa?r|tujhe|jaana?|hai|hain|shayari"#,
        "Punjabi": #"punjabi|panjabi|bhangra|desi|sidhu|diljit|jatt|munde|kudi"#,
        "Tamil": #"tamil|kollywood|kuthu"#,
        "Telugu": #"telugu|tollywood"#,
        "Malayalam": #"malayalam|mollywood"#,
        "Kannada": #"kannada|sandalwood"#,
        "Bengali": #"bengali|bangla|bangladeshi?"#,
        "Marathi": #"marathi"#,
        "Gujarati": #"gujarati|garba|dandiya"#,
        "Urdu": #"urdu|qawwali|pakistani?|ghazal|coke studio"#,
        "Spanish": #"spanish|espanol|latin[oa]?s?|reg+aeton|cumbia|bachata|salsa|perreo|popurri"#,
        "Portuguese": #"portugues|brasil(?:eir[oa]s?)?|brazil(?:ian)?|sertanej[oa]|pagode|forro|baile funk|funk carioca"#,
        "French": #"french|francais(?:es?)?"#,
        "German": #"german|deutsch(?:e[rsn]?)?|schlager"#,
        "Italian": #"italian[oaie]?"#,
        "Turkish": #"turkish|turkce|turk"#,
        "Arabic": #"arabic|arab|khaleeji"#,
        "Persian": #"persian|iranian|irani|farsi"#,
        "Korean": #"korean|k-?pop"#,
        "Japanese": #"japanese|j-?pop|anime"#,
        "Chinese": #"chinese|mandopop|cantopop|c-?pop"#,
        "Indonesian": #"indonesian?|dangdut"#,
        "Filipino": #"filipino|opm|tagalog|pinoy"#,
        "Russian": #"russian"#,
        "Swahili": #"swahili|bongo"#,
    ]
    /// A mashup counts as English only if somebody who sings in English is named in it.
    private static let known: [String] = (DjLanguage.all.first { $0.name == "English" }?.singers.filter { $0 != "Queen" } ?? []) + ["Justin Bieber", "Ariana Grande", "Post Malone", "Drake", "Eminem", "Katy Perry", "Lady Gaga", "Adele", "Maroon 5", "Beyonc\u{E9}", "Britney Spears", "Doja Cat", "Olivia Rodrigo", "Harry Styles", "Sabrina Carpenter", "Kendrick Lamar", "Travis Scott", "Miley Cyrus", "Selena Gomez", "Shawn Mendes", "The Chainsmokers", "David Guetta", "One Direction", "ABBA", "Linkin Park", "Backstreet Boys", "Whitney Houston", "Lana Del Rey", "Charlie Puth", "Sia"]
    private static let foreign: [String] = DjLanguage.all.filter { $0.name != "English" }.flatMap(\.singers)
    private static let foreignBare = Set(foreign.map(bare))

    private static func words(_ parts: [String]) -> NSRegularExpression { try! NSRegularExpression(pattern: "(?<![\\p{L}\\p{Nd}])(?:" + parts.joined(separator: "|") + ")(?![\\p{L}\\p{Nd}])") }
    private static func escape(_ s: String) -> String { NSRegularExpression.escapedPattern(for: plainText(s)) }
    private static let own: [String: NSRegularExpression] = marks.mapValues { words([$0]) }
    private static let others: [String: NSRegularExpression] = Dictionary(uniqueKeysWithValues: DjLanguage.all.map { l in (l.name, words(marks.filter { $0.key != l.name }.map(\.value))) })
    private static let foreignNamed = words(foreign.filter { $0.count >= 5 }.map(escape))
    private static let knownNamed = words(known.map { escape($0.hasPrefix("The ") ? String($0.dropFirst(4)) : $0) })
    private static func has(_ r: NSRegularExpression?, _ s: String) -> Bool { r?.firstMatch(in: s, range: NSRange(location: 0, length: (s as NSString).length)) != nil }

    /// To search with: somebody new each time, because "mashup" alone finds those of every country.
    static func englishMashup() -> String { (known.randomElement() ?? "Dua Lipa") + " mashup" }

    /// Only its letters and digits, small and without accents.
    static func bare(_ s: String) -> String { plainText(s).filter { $0.isLetter || $0.isNumber } }
    static func by(_ song: Spotify.Song, _ singer: String) -> Bool { song.artist.components(separatedBy: ", ").contains { bare($0) == bare(singer) } }
    /// Written in letters that can't be compared with a name in ours.
    static func otherLetters(_ s: String) -> Bool { s.contains(where: \.isLetter) && !s.contains { $0.isASCII && $0.isLetter } }

    static func fits(_ song: Spotify.Song, _ language: DjLanguage, mashup: Bool) -> Bool {
        let text = plainText(song.title + " | " + song.artist)
        if language.name != "English" { return !mashup || has(own[language.name], text) || !has(others[language.name], text) }
        if text.unicodeScalars.contains(where: { $0.properties.isAlphabetic && $0.value > 0x24F }) { return false }
        if song.artist.components(separatedBy: ", ").contains(where: { foreignBare.contains(bare($0)) }) || has(foreignNamed, text) { return false }
        return !has(others["English"], text) && (!mashup || has(knownNamed, text))
    }
}

/// Finds random songs and finished mashups in the person's languages through Spotify's search. It only looks; Spotify's own app plays them.
final class MixFinder {
    private static let mix = try! NSRegularExpression(pattern: #"mash[\s-]?up|mega[\s-]?mix|medley|non[\s-]?stop|mixtape|\bdj mix\b|popurr[ií]|pot[\s-]?pourri|मैशअप|매쉬업|マッシュアップ|メドレー"#, options: .caseInsensitive)
    private static let odd = try! NSRegularExpression(pattern: #"karaoke|tribute|instrumental|commentary|made famous|in the style of|ringtone|\bintro\b|\binterlude\b|\bskit\b"#, options: .caseInsensitive)
    private static func has(_ r: NSRegularExpression, _ s: String) -> Bool { r.firstMatch(in: s, range: NSRange(location: 0, length: (s as NSString).length)) != nil }

    struct Found { let song: Spotify.Song, language: String, mashup: Bool; var why: String { mashup ? "\(language) mashup" : language } }

    private let spotify: Spotify
    private var had = Set<String>(), turns: [DjLanguage] = [], mashupTurn = false
    init(_ spotify: Spotify) { self.spotify = spotify }

    static func chosen(_ c: Choices) -> [DjLanguage] { let own = DjLanguage.all.filter { c.djLanguages.contains($0.name) }; return own.isEmpty ? DjLanguage.all : own }
    func newChoice() { turns = [] }

    private func turn(_ c: Choices) -> DjLanguage {
        if turns.isEmpty { turns = Self.chosen(c).shuffled() }
        return turns.removeLast()
    }

    /// A few searches in different languages, dealt out in turn so that neither one artist nor one language comes in a row.
    @MainActor func gather(_ want: Int, _ c: Choices) async -> (songs: [Found], problem: String?) {
        var made: [Found] = [], problem: String?
        for round in 0..<2 where made.count < want / 2 && problem == nil {
            var asks: [(DjLanguage, Bool)] = []
            for _ in 0..<(want / 3) {
                let mashup: Bool
                switch c.djMix {
                case .songs: mashup = false
                case .mashups: mashup = true
                case .both: mashupTurn.toggle(); mashup = round == 0 && mashupTurn
                }
                asks.append((turn(c), mashup))
            }
            let jobs = asks.map { l, m in Task { @MainActor in await self.search(l, m) } }
            var found: [[Found]] = []
            for j in jobs { let (songs, wrong) = await j.value; found.append(songs); problem = problem ?? wrong }
            for row in 0..<10 { for songs in found where row < songs.count && made.count < want { if had.insert(Self.key(songs[row])).inserted { made.append(songs[row]) } } }
        }
        if had.count > 2000 { had = [] }
        return (made, made.isEmpty ? problem : nil)
    }

    @MainActor private func search(_ language: DjLanguage, _ mashup: Bool) async -> ([Found], String?) {
        let singer = language.singers.randomElement() ?? "", english = mashup && language.name == "English"
        var ask = english ? Tongue.englishMashup() : mashup ? language.words.randomElement() ?? "mashup" : "artist:\"\(singer)\"", from = Int.random(in: 0..<(mashup ? 5 : 6)) * 10
        for go in 0..<(mashup ? 3 : 2) {
            if go == 1 { from = 0 }
            if go == 2 { ask = english ? Tongue.englishMashup() : "\(language.name) mashup" }
            let (all, problem) = await spotify.find(ask, from: from)
            if let problem { return ([], problem) }
            var fit = all.filter { s in s.uri != nil && (mashup ? Self.has(Self.mix, s.title) : !Self.has(Self.mix, s.title) && !Self.has(Self.odd, s.title)) }
            // Spotify also finds artists with a similar name. One in other letters can't be compared, so that counts.
            if !mashup { let own = fit.filter { Tongue.by($0, singer) }; fit = own.isEmpty ? fit.filter { Tongue.otherLetters($0.artist) } : own }
            let picks = fit.filter { Tongue.fits($0, language, mashup: mashup) }.map { Found(song: $0, language: language.name, mashup: mashup) }.filter { !had.contains(Self.key($0)) }
            if !picks.isEmpty { return (picks.shuffled(), nil) }
        }
        return ([], nil)
    }

    /// The same song in another version counts as the same, but mashups are often told apart only by what stands behind the name.
    private static func key(_ f: Found) -> String {
        let title = f.mashup ? f.song.title : f.song.title.replacingOccurrences(of: #"\s+-\s.*$|\s*[\(\[].*$"#, with: "", options: .regularExpression)
        return plainText(title) + "|" + plainText(f.song.artist.components(separatedBy: ", ")[0])
    }
}
