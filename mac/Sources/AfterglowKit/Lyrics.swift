import Foundation

public struct TimedWord: Equatable {
    public var text: String
    public var start: Double
    public var end: Double
    /// False inside a line without spaces, such as a Chinese one.
    public var spaceBefore = true
    /// An emoji, or "#" and the name of an icon (see IconShapes), that appears beside the word.
    public var icon: String?
}

public struct LyricLine { public let start: Double, end: Double; public var words: [TimedWord] }

/// The few words that are on screen together.
public struct Phrase: Equatable { public let start: Double, end: Double, words: [TimedWord] }

/// Reads LRC text: "[00:12.30]a line", optionally with a time for every word ("<00:12.80>").
public enum LrcParser {
    private static let lineTag = try! NSRegularExpression(pattern: #"\[(\d+):(\d{1,2})(?:[.:](\d{1,3}))?\]"#)
    private static let wordTag = try! NSRegularExpression(pattern: #"<(\d+):(\d{1,2})(?:[.:](\d{1,3}))?>"#)
    private static let offsetTag = try! NSRegularExpression(pattern: #"^\s*\[offset:\s*([+-]?\d+)\s*\]"#, options: .caseInsensitive)

    public static func parse(_ lrc: String, duration: Double = 0) -> [LyricLine] {
        var offset = 0.0
        var raw: [(start: Double, text: String)] = []
        for row in lrc.components(separatedBy: .newlines) {
            let whole = row as NSString
            if let m = offsetTag.firstMatch(in: row, range: NSRange(location: 0, length: whole.length)) {
                offset = (Double(whole.substring(with: m.range(at: 1)).replacingOccurrences(of: "+", with: "")) ?? 0) / 1000
                continue
            }
            // A line may carry several time tags at its start ("[00:10.00][01:10.00]text").
            let line = row.trimmingCharacters(in: .whitespaces) as NSString
            var at = 0
            var stamps: [Double] = []
            while let m = lineTag.firstMatch(in: line as String, options: .anchored, range: NSRange(location: at, length: line.length - at)) {
                stamps.append(seconds(m, line))
                at = m.range.location + m.range.length
                while at < line.length, line.character(at: at) == 32 { at += 1 }
            }
            let text = line.substring(from: at).trimmingCharacters(in: .whitespaces)
            raw += stamps.map { ($0, text) }
        }
        raw = raw.enumerated().sorted { ($0.element.start, $0.offset) < ($1.element.start, $1.offset) }.map(\.element)

        var result: [LyricLine] = []
        for (i, item) in raw.enumerated() where !item.text.isEmpty {      // a blank line only ends the one before it
            let start = item.start
            let end = i + 1 < raw.count ? raw[i + 1].start : duration > start ? duration : start + 5
            let tagged = wordTag.firstMatch(in: item.text, range: NSRange(location: 0, length: (item.text as NSString).length)) != nil
            var words = tagged ? fromWordTags(item.text, start, end) : estimate(item.text, start, end)
            if words.isEmpty { continue }
            // A positive LRC offset means the lyrics should appear sooner.
            for w in words.indices { words[w].start -= offset; words[w].end -= offset }
            result.append(LyricLine(start: start - offset, end: end - offset, words: words))
        }
        return result
    }

    private static func seconds(_ m: NSTextCheckingResult, _ s: NSString) -> Double {
        let part = m.range(at: 3).location == NSNotFound ? "" : s.substring(with: m.range(at: 3))
        return (Double(s.substring(with: m.range(at: 1))) ?? 0) * 60 + (Double(s.substring(with: m.range(at: 2))) ?? 0) + (part.isEmpty ? 0 : Double("0." + part) ?? 0)
    }

    private static func fromWordTags(_ text: String, _ start: Double, _ end: Double) -> [TimedWord] {
        let s = text as NSString
        let tags = wordTag.matches(in: text, range: NSRange(location: 0, length: s.length))
        var words: [TimedWord] = []
        func add(_ part: String, _ from: Double, _ to: Double) {
            let tokens = tokenize(part)
            if !tokens.isEmpty { words += spread(tokens, from, max(from + 0.05, to)) }
        }
        add(s.substring(to: tags[0].range.location), start, seconds(tags[0], s))
        for (i, tag) in tags.enumerated() {
            let from = tag.range.location + tag.range.length
            let next = i + 1 < tags.count ? tags[i + 1] : nil
            let at = seconds(tag, s)
            add(s.substring(with: NSRange(location: from, length: (next?.range.location ?? s.length) - from)), at, next.map { seconds($0, s) } ?? min(end, at + 1.2))
        }
        return words
    }

    /// Shares a line's time between its words by length, without stretching over long pauses.
    public static func estimate(_ text: String, _ start: Double, _ end: Double) -> [TimedWord] {
        let tokens = tokenize(text)
        let natural = tokens.reduce(0) { $0 + weight($1.text) } * 0.14 + 0.5
        return spread(tokens, start, start + max(0.1, min((end - start) * 0.94, natural)))
    }

    private static func weight(_ word: String) -> Double {
        let letters = word.reduce(0) { $0 + (!($1.isLetter || $1.isNumber) ? 0 : isCjk($1) ? 3 : 1) }
        return Double(max(1, letters)) + 1.5 + (",;.!?".contains(word.last ?? " ") ? 1.5 : 0)
    }

    private static func spread(_ tokens: [(text: String, space: Bool)], _ start: Double, _ end: Double) -> [TimedWord] {
        let total = tokens.reduce(0) { $0 + weight($1.text) }
        var t = start
        return tokens.map { text, space in
            let next = t + (end - start) * weight(text) / total
            defer { t = next }
            return TimedWord(text: text, start: t, end: next, spaceBefore: space)
        }
    }

    private static func tokenize(_ text: String) -> [(text: String, space: Bool)] {
        text.split(whereSeparator: \.isWhitespace).map(String.init).flatMap { part -> [(text: String, space: Bool)] in
            // Chinese and Japanese lines have no spaces, so show them in short groups.
            guard part.count > 3, part.contains(where: isCjk) else { return [(part, true)] }
            let all = Array(part)
            return stride(from: 0, to: all.count, by: 3).map { (String(all[$0..<min($0 + 3, all.count)]), $0 == 0) }
        }
    }

    private static func isCjk(_ c: Character) -> Bool { c.unicodeScalars.first.map { (0x3040...0x30FF).contains($0.value) || (0x3400...0x9FFF).contains($0.value) } ?? false }
}

public final class LyricsTimeline {
    public let phrases: [Phrase]
    /// The whole lines, for the styles that need them.
    public let lines: [LyricLine]
    private static let maxWords = 4, maxChars = 20, linger = 1.4

    public init?(lrc: String?, duration: Double = 0, emojis: EmojiBook? = nil, level: EmojiLevel = .maximum, icons: IconStyle = .emoji) {
        guard let lrc, !lrc.isEmpty else { return nil }
        let plain = LrcParser.parse(lrc, duration: duration)
        if plain.isEmpty { return nil }
        lines = emojis?.decorate(plain, level, icons) ?? plain
        let groups = lines.flatMap { Self.split($0.words) }
        phrases = groups.enumerated().map { i, words in
            let end = words.last!.end + Self.linger
            return Phrase(start: words[0].start, end: i + 1 < groups.count ? min(end, groups[i + 1][0].start) : end, words: words)
        }
    }

    /// The phrase on screen at time t; nil during a gap.
    public func find(_ t: Double) -> Int? {
        var lo = 0, hi = phrases.count - 1, found = -1
        while lo <= hi {
            let mid = (lo + hi) / 2
            if phrases[mid].start <= t { found = mid; lo = mid + 1 } else { hi = mid - 1 }
        }
        return found >= 0 && t < phrases[found].end ? found : nil
    }

    /// When the next phrase begins; infinity after the last one.
    public func nextStart(_ t: Double) -> Double { phrases.first { $0.start > t }?.start ?? .infinity }

    /// Splits a line into evenly sized groups so a lone word is not left at the end.
    private static func split(_ words: [TimedWord]) -> [[TimedWord]] {
        let chars = Double(words.reduce(0) { $0 + $1.text.count + 1 })
        let parts = max((Double(words.count) / Double(maxWords)).rounded(.up), (chars / Double(maxChars + 2)).rounded(.up))
        let target = chars / parts
        var groups: [[TimedWord]] = []
        var used = 0.0
        for w in words {
            let length = Double(w.text.count + 1)
            if groups.isEmpty || groups[groups.count - 1].count >= maxWords || (used + length / 2 > target && groups.count < Int(parts)) { groups.append([]); used = 0 }
            groups[groups.count - 1].append(w)
            used += length
        }
        return groups
    }
}

/// Chooses emojis for lyrics from emojis.json, which the Windows app uses too: phrases first, then words in any form, then the mood of the line.
public final class EmojiBook {
    /// With "some", the least time between two emojis.
    private static let someGap = 7.0
    private var words: [String: [String]] = [:]
    private var phrases: [String: [(tokens: [String], emojis: [String])]] = [:]
    private var skip = Set<String>(), other: [String: String] = [:]
    private var moods: [(words: Set<String>, emojis: [String])] = [], anyMood: [String] = []
    public private(set) var count = 0

    /// `canShow`: leaves out emojis that this version of macOS can't draw.
    public init?(json: Data, canShow: ((String) -> Bool)? = nil) {
        guard let root = try? JSONSerialization.jsonObject(with: json) as? [String: Any], let groups = root["words"] as? [String: [String: String]] else { return nil }
        func emojis(_ s: String) -> [String] { s.split(separator: " ").map(String.init).filter { canShow?($0) ?? true } }
        for (_, group) in groups.sorted(by: { $0.key < $1.key }) {
            for (names, text) in group.sorted(by: { $0.key < $1.key }) {
                let list = emojis(text)
                for entry in names.split(separator: ",") {
                    let tokens = entry.split(separator: " ").map { Self.plain(String($0)) }.filter { !$0.isEmpty }
                    if tokens.isEmpty { continue }
                    count += 1
                    if list.isEmpty { continue }
                    if tokens.count == 1 { words[tokens[0]] = list } else { phrases[tokens[0], default: []].append((tokens, list)) }
                }
            }
        }
        for key in phrases.keys { phrases[key]!.sort { ($1.tokens.count, $0.tokens.joined()) < ($0.tokens.count, $1.tokens.joined()) } }
        for (form, word) in root["forms"] as? [String: String] ?? [:] { other[Self.plain(form)] = Self.plain(word) }
        skip = Set((root["skip"] as? String ?? "").split(separator: " ").map { Self.plain(String($0)) })
        for (name, text) in (root["moods"] as? [String: String] ?? [:]).sorted(by: { $0.key < $1.key }) {
            let list = emojis(text)
            if name.trimmingCharacters(in: .whitespaces).isEmpty { anyMood = list }
            else if !list.isEmpty { moods.append((Set(name.split(separator: " ").map { Self.plain(String($0)) }), list)) }
        }
    }

    /// Lower case, straight apostrophes, no punctuation around it.
    private static func plain(_ s: String) -> String {
        s.replacingOccurrences(of: "\u{2019}", with: "'").lowercased().trimmingCharacters(in: CharacterSet.alphanumerics.inverted)
    }

    /// The word itself, then the plain words it may be a form of: running, runs, run's, runnin'.
    private func forms(_ raw: String) -> [String] {
        var w = Self.plain(raw)
        if w.isEmpty { return [] }
        var all = [w]
        if let o = other[w] { all.append(o) }
        if let cut = w.firstIndex(of: "'"), cut > w.startIndex { w = String(w[..<cut]); all.append(w) }
        else if w.hasSuffix("in"), let last = raw.trimmingCharacters(in: CharacterSet(charactersIn: ".,!?;)\"")).last, last == "'" || last == "\u{2019}" { w += "g" }
        func without(_ n: Int) -> String { String(w.dropLast(n)) }
        if w.count > 4, w.hasSuffix("ies") || w.hasSuffix("ied") { all.append(without(3) + "y") }
        if w.count > 4, w.hasSuffix("es") { all.append(without(2)) }
        if w.count > 3, w.hasSuffix("s"), !w.hasSuffix("ss") { all.append(without(1)) }
        guard let stem = w.count > 5 && w.hasSuffix("ing") ? without(3) : w.count > 4 && w.hasSuffix("ed") ? without(2) : nil else { return all }
        all += [stem, stem + "e"]
        if stem.count > 3, stem.last == stem.dropLast().last { all.append(String(stem.dropLast())) }
        return all
    }

    /// Whether the book has a picture for a word. For the checks.
    func knows(_ word: String) -> Bool { match([forms(word)], 0).emojis != nil }

    /// Returns the same lines with emojis attached to words.
    func decorate(_ lines: [LyricLine], _ level: EmojiLevel, _ style: IconStyle) -> [LyricLine] {
        if level == .off { return lines }
        var used: [String: Int] = [:], turn = 0, last = -Double.infinity
        /// Whichever was shown longest ago; new ones in the order they are listed.
        func next(_ options: [String]) -> String {
            let best = options.enumerated().min { (used[$0.element] ?? 0, $0.offset) < (used[$1.element] ?? 0, $1.offset) }!.element
            turn += 1
            used[best] = turn
            return best
        }
        func pick(_ options: [String]) -> String? {
            if style == .emoji { return next(options) }
            var icons: [String] = []
            for o in options { if let icon = IconShapes.stand(for: o), !icons.contains(icon) { icons.append(icon) } }
            return !icons.isEmpty ? next(icons) : style == .mixed ? next(options) : nil
        }
        return lines.map { line in
            var line = line, any = false, i = 0
            let forms = line.words.map { self.forms($0.text) }
            while i < line.words.count {
                let (options, length) = match(forms, i)
                guard let options else { i += 1; continue }
                let at = i + length - 1
                i = at + 1
                any = true
                if level == .some, line.words[at].start - last < Self.someGap { continue }
                guard let icon = pick(options) else { continue }
                last = line.words[at].start
                line.words[at].icon = icon
            }
            if !any, level == .maximum, !line.words.isEmpty {
                let m = mood(forms)
                if !m.isEmpty { line.words[line.words.count - 1].icon = pick(m) }
            }
            return line
        }
    }

    /// The longest phrase that starts here, or else this word.
    private func match(_ line: [[String]], _ at: Int) -> (emojis: [String]?, length: Int) {
        for first in line[at] {
            for (tokens, emojis) in phrases[first] ?? [] where at + tokens.count <= line.count && (1..<tokens.count).allSatisfy({ line[at + $0].contains(tokens[$0]) }) { return (emojis, tokens.count) }
        }
        guard let word = line[at].first, !skip.contains(word) else { return (nil, 0) }
        for form in line[at] where !skip.contains(form) { if let e = words[form] { return (e, 1) } }
        return (nil, 0)
    }

    private func mood(_ line: [[String]]) -> [String] {
        var best = anyMood, most = 0
        for m in moods { let hits = line.filter { $0.contains(where: m.words.contains) }.count; if hits > most { most = hits; best = m.emojis } }
        return best
    }
}
