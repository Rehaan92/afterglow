package io.github.rehaan92.afterglow

import kotlin.math.ceil
import kotlin.math.max
import kotlin.math.min

data class TimedWord(val text: String, val start: Double, val end: Double, val spaceBefore: Boolean = true, val icon: WordIcon? = null)
data class LyricLine(val start: Double, val end: Double, val words: List<TimedWord>)

/** The few words that are on screen together. */
data class Phrase(val start: Double, val end: Double, val words: List<TimedWord>)

object LrcParser {
    private val lineTag = Regex("""\[(\d+):(\d{1,2})(?:[.:](\d{1,3}))?\]""")
    private val wordTag = Regex("""<(\d+):(\d{1,2})(?:[.:](\d{1,3}))?>""")
    private val offsetTag = Regex("""^\s*\[offset:\s*([+-]?\d+)\s*\]""", RegexOption.IGNORE_CASE)

    fun parse(lrc: String, duration: Double = 0.0): List<LyricLine> {
        var offset = 0.0
        val raw = ArrayList<Pair<Double, String>>()
        for (row in lrc.lineSequence()) {
            val shift = offsetTag.find(row)
            if (shift != null) {
                offset = shift.groupValues[1].removePrefix("+").toInt() / 1000.0
                continue
            }
            // A line may carry several time tags at its start ("[00:10.00][01:10.00]text").
            val line = row.trim()
            var pos = 0
            val stamps = ArrayList<Double>()
            while (true) {
                val m = lineTag.find(line, pos)?.takeIf { it.range.first == pos } ?: break
                stamps += seconds(m)
                pos = m.range.last + 1
                while (pos < line.length && line[pos] == ' ') pos++
            }
            stamps.forEach { raw += it to line.substring(pos).trim() }
        }
        raw.sortBy { it.first }

        val result = ArrayList<LyricLine>()
        raw.forEachIndexed { i, (start, text) ->
            if (text.isEmpty()) return@forEachIndexed          // blank line = the previous line ends here
            val end = if (i + 1 < raw.size) raw[i + 1].first else if (duration > start) duration else start + 5
            var words = if (wordTag.containsMatchIn(text)) fromWordTags(text, start, end) else estimate(text, start, end)
            if (words.isEmpty()) return@forEachIndexed
            // A positive LRC offset means the lyrics should appear sooner.
            if (offset != 0.0) words = words.map { it.copy(start = it.start - offset, end = it.end - offset) }
            result += LyricLine(start - offset, end - offset, words)
        }
        return result
    }

    private fun seconds(m: MatchResult): Double {
        val (min, sec, part) = m.destructured
        return min.toInt() * 60 + sec.toInt() + if (part.isEmpty()) 0.0 else "0.$part".toDouble()
    }

    private fun fromWordTags(text: String, start: Double, end: Double): List<TimedWord> {
        val tags = wordTag.findAll(text).toList()
        val words = ArrayList<TimedWord>()
        fun add(part: String, from: Double, to: Double) {
            if (part.isNotBlank()) words += spread(tokenize(part), from, max(from + 0.05, to))
        }
        add(text.substring(0, tags[0].range.first), start, seconds(tags[0]))
        tags.forEachIndexed { i, tag ->
            val next = tags.getOrNull(i + 1)
            val s = seconds(tag)
            add(text.substring(tag.range.last + 1, next?.range?.first ?: text.length), s, next?.let(::seconds) ?: min(end, s + 1.2))
        }
        return words
    }

    /** Shares a line's time between its words by length, without stretching over long pauses. */
    fun estimate(text: String, start: Double, end: Double): List<TimedWord> {
        val tokens = tokenize(text)
        val natural = tokens.sumOf { weight(it.first) } * 0.14 + 0.5
        return spread(tokens, start, start + max(0.1, min((end - start) * 0.94, natural)))
    }

    private fun weight(word: String): Double {
        val letters = word.sumOf { c -> (if (!c.isLetterOrDigit()) 0 else if (isCjk(c)) 3 else 1).toInt() }
        return max(1, letters) + 1.5 + if (word.last() in ",;.!?") 1.5 else 0.0
    }

    private fun spread(tokens: List<Pair<String, Boolean>>, start: Double, end: Double): List<TimedWord> {
        val total = tokens.sumOf { weight(it.first) }
        var t = start
        return tokens.map { (text, space) ->
            val next = t + (end - start) * weight(text) / total
            TimedWord(text, t, next, space).also { t = next }
        }
    }

    private fun tokenize(text: String): List<Pair<String, Boolean>> = text.split(Regex("\\s+")).filter { it.isNotEmpty() }.flatMap { part ->
        // Chinese and Japanese lines have no spaces, so show them in short groups.
        if (part.length > 3 && part.any(::isCjk)) part.chunked(3).mapIndexed { i, s -> s to (i == 0) } else listOf(part to true)
    }

    private fun isCjk(c: Char) = c in '\u3040'..'\u30FF' || c in '\u3400'..'\u9FFF'
}

class LyricsTimeline private constructor(val phrases: List<Phrase>) {
    /** Index of the phrase on screen at time t, or -1 during a gap. */
    fun find(t: Double): Int {
        val i = before(t)
        return if (i >= 0 && t < phrases[i].end) i else -1
    }

    /** The last phrase that has started. */
    fun before(t: Double): Int {
        var lo = 0; var hi = phrases.size - 1; var found = -1
        while (lo <= hi) {
            val mid = (lo + hi) / 2
            if (phrases[mid].start <= t) { found = mid; lo = mid + 1 } else hi = mid - 1
        }
        return found
    }

    fun nextStart(t: Double): Double = phrases.getOrNull(before(t) + 1)?.start ?: Double.POSITIVE_INFINITY

    companion object {
        private const val MAX_WORDS = 4
        private const val MAX_CHARS = 20
        private const val LINGER = 1.4
        private const val ICON_GAP = 7.0

        fun fromLrc(lrc: String?, duration: Double = 0.0): LyricsTimeline? {
            if (lrc.isNullOrBlank()) return null
            val groups = LrcParser.parse(lrc, duration).flatMap { split(it.words) }
            if (groups.isEmpty()) return null
            var lastIcon: WordIcon? = null
            var lastTime = Double.NEGATIVE_INFINITY
            return LyricsTimeline(groups.mapIndexed { i, group ->
                val words = group.toMutableList()
                for (w in words.indices) {
                    val icon = WordIcon.of(words[w].text)
                    if (icon == null || icon == lastIcon || words[w].start - lastTime < ICON_GAP) continue
                    words[w] = words[w].copy(icon = icon)
                    lastIcon = icon
                    lastTime = words[w].start
                    break
                }
                val end = words.last().end + LINGER
                Phrase(words[0].start, groups.getOrNull(i + 1)?.let { min(end, it[0].start) } ?: end, words)
            })
        }

        /** Splits a line into evenly sized groups so a lone word is not left at the end. */
        private fun split(words: List<TimedWord>): List<List<TimedWord>> {
            val chars = words.sumOf { it.text.length + 1 }
            val parts = max(ceil(words.size / MAX_WORDS.toDouble()), ceil(chars / (MAX_CHARS + 2.0)))
            val target = chars / parts
            val groups = ArrayList<MutableList<TimedWord>>()
            var used = 0.0
            for (w in words) {
                val len = w.text.length + 1.0
                if (groups.isEmpty() || groups.last().size >= MAX_WORDS || used + len / 2 > target) { groups += ArrayList<TimedWord>(); used = 0.0 }
                groups.last() += w
                used += len
            }
            return groups
        }
    }
}

/** Words that get a small picture. */
enum class WordIcon(private val words: String) {
    PERSON("me myself you yourself he she him her man woman boy girl baby friend lover stranger somebody someone we us people everybody everyone together friends crowd"),
    HEART("heart hearts love loved loving loves"),
    PLANE("fly flying flew plane airplane flight wings"),
    MOON("moon moonlight night nights midnight tonight"),
    SUN("sun sunshine sunlight sunrise summer morning"),
    STAR("star stars starlight"),
    CLOUD("cloud clouds sky skies"),
    BOLT("lightning thunder electric electricity power energy"),
    HOME("home house"),
    PHONE("phone call calling called telephone"),
    CAR("car cars drive driving drove"),
    GLOBE("world earth globe planet"),
    CLOCK("time clock hour hours minute minutes"),
    MAIL("letter letters mail message"),
    LOCK("lock locked secret secrets"),
    EYE("eye eyes see watching"),
    MUSIC("music song songs sing singing melody"),
    BULB("light lights idea");

    companion object {
        private val map = entries.flatMap { icon -> icon.words.split(' ').map { it to icon } }.toMap()

        fun of(word: String): WordIcon? {
            val key = word.filter { it.isLetter() || it == '\'' || it == '\u2019' }.lowercase()
            val cut = key.indexOfAny(charArrayOf('\'', '\u2019'))
            return map[if (cut > 0) key.substring(0, cut) else key]     // "heart's" -> "heart"
        }
    }
}
