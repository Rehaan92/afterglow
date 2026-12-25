import Foundation

public struct TimedWord: Equatable {
    public var text: String
    public var start: Double
    public var end: Double
    public var emoji: String?
}

public struct LyricLine { public let start: Double, end: Double, words: [TimedWord] }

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
        let natural = tokens.reduce(0) { $0 + weight($1) } * 0.14 + 0.5
        return spread(tokens, start, start + max(0.1, min((end - start) * 0.94, natural)))
    }

    private static func weight(_ word: String) -> Double {
        let letters = word.reduce(0) { $0 + (!($1.isLetter || $1.isNumber) ? 0 : isCjk($1) ? 3 : 1) }
        return Double(max(1, letters)) + 1.5 + (",;.!?".contains(word.last ?? " ") ? 1.5 : 0)
    }

    private static func spread(_ tokens: [String], _ start: Double, _ end: Double) -> [TimedWord] {
        let total = tokens.reduce(0) { $0 + weight($1) }
        var t = start
        return tokens.map { text in
            let next = t + (end - start) * weight(text) / total
            defer { t = next }
            return TimedWord(text: text, start: t, end: next)
        }
    }

    private static func tokenize(_ text: String) -> [String] {
        text.split(whereSeparator: \.isWhitespace).map(String.init).flatMap { part -> [String] in
            // Chinese and Japanese lines have no spaces, so show them in short groups.
            guard part.count > 3, part.contains(where: isCjk) else { return [part] }
            let all = Array(part)
            return stride(from: 0, to: all.count, by: 3).map { String(all[$0..<min($0 + 3, all.count)]) }
        }
    }

    private static func isCjk(_ c: Character) -> Bool { c.unicodeScalars.first.map { (0x3040...0x30FF).contains($0.value) || (0x3400...0x9FFF).contains($0.value) } ?? false }
}

public final class LyricsTimeline {
    public let phrases: [Phrase]
    private static let maxWords = 4, maxChars = 20, linger = 1.4, emojiGap = 4.0

    public init?(lrc: String?, duration: Double = 0, emojis: EmojiBook? = nil) {
        guard let lrc, !lrc.isEmpty else { return nil }
        var groups = LrcParser.parse(lrc, duration: duration).flatMap { Self.split($0.words) }
        if groups.isEmpty { return nil }
        var last = -Double.infinity
        for g in groups.indices {
            for w in groups[g].indices where groups[g][w].start - last >= Self.emojiGap {
                guard let found = emojis?.pick(groups[g][w].text) else { continue }
                groups[g][w].emoji = found
                last = groups[g][w].start
                break
            }
        }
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

/// The list of words and emojis that the Windows app uses too (src/Afterglow/Assets/emojis.json).
public final class EmojiBook {
    private var words: [String: [String]] = [:]
    private var forms: [String: String] = [:]
    private var skip = Set<String>()
    private var turn: [String: Int] = [:]
    public var count: Int { words.count }

    public init?(json: Data) {
        guard let root = try? JSONSerialization.jsonObject(with: json) as? [String: Any], let groups = root["words"] as? [String: [String: String]] else { return nil }
        for group in groups.values {
            for (names, emojis) in group {
                let list = emojis.split(separator: " ").map(String.init)
                for name in names.split(separator: ",").map({ Self.plain(String($0)) }) where !name.contains(" ") && !list.isEmpty { words[name] = list }
            }
        }
        for (form, word) in root["forms"] as? [String: String] ?? [:] { forms[form] = word }
        skip = Set((root["skip"] as? String ?? "").split(separator: " ").map { Self.plain(String($0)) })
    }

    private static func plain(_ s: String) -> String {
        s.replacingOccurrences(of: "\u{2019}", with: "'").lowercased().trimmingCharacters(in: CharacterSet.alphanumerics.inverted)
    }

    /// Takes turns when a word has several emojis.
    public func pick(_ raw: String) -> String? {
        var w = Self.plain(raw)
        if let cut = w.firstIndex(of: "'"), !skip.contains(w) { w = String(w[..<cut]) }
        if w.isEmpty || skip.contains(w) { return nil }
        var tries = [w]
        if let f = forms[w] { tries.append(f) }
        for ending in ["s", "es", "ing", "ed", "d"] where w.count > ending.count + 2 && w.hasSuffix(ending) {
            let stem = String(w.dropLast(ending.count))
            tries += [stem, stem + "e"]
            if let a = stem.last, stem.dropLast().last == a { tries.append(String(stem.dropLast())) }       // running -> run
        }
        guard let key = tries.first(where: { words[$0] != nil }), let list = words[key] else { return nil }
        let n = turn[key, default: 0]
        turn[key] = n + 1
        return list[n % list.count]
    }
}
