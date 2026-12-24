package io.github.rehaan92.afterglow

import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

class CoreTest {
    @Test fun clockRunsPausesSeeksAndNeverGoesBack() {
        var now = 0.0
        val c = PlaybackClock { now }
        c.duration = 200.0; c.report(10.0); c.setPlaying(true)
        now = 2.0; assertEquals(12.0, c.position, 1e-6)
        c.report(11.6); assertEquals("small correction is not a jump", 12.0, c.position, 1e-6)
        var last = c.position
        repeat(300) { now += 0.0167; assertTrue(c.position >= last); last = c.position }
        assertEquals(11.6 + now - 2, c.position, 0.01)
        c.report(90.0); assertEquals(90.0, c.position, 1e-6)
        c.setPlaying(false); now += 50; assertEquals(90.0, c.position, 1e-6)
        c.setPlaying(true); now += 500; assertEquals(200.0, c.position, 1e-6)
    }

    @Test fun parsesLines() {
        val lines = LrcParser.parse("[ti:x]\n[00:10.50]one two three\n[00:12.00]\n[00:20.00][00:30.00]again now\n", 40.0)
        assertEquals(listOf(10.5, 20.0, 30.0), lines.map { it.start })
        assertEquals(12.0, lines[0].end, 1e-9)
        assertTrue(lines[0].words.last().end <= 12)
        assertTrue(LrcParser.estimate("just a few", 0.0, 60.0).last().end < 4)
        assertEquals(9.5, LrcParser.parse("[offset:+500]\n[00:10.00]hi")[0].start, 1e-9)
        assertEquals(3, LrcParser.estimate("\u4F60\u597D\u4E16\u754C\u4F60\u597D\u4E16", 0.0, 4.0).size)
        assertNull(LyricsTimeline.fromLrc("no tags here"))
    }

    @Test fun usesWordTags() {
        val w = LrcParser.parse("[00:05.00]<00:05.00>slow <00:06.50>fast <00:07.00>end")[0].words
        assertEquals(listOf("slow", "fast", "end"), w.map { it.text })
        assertEquals(6.5, w[1].start, 1e-9); assertEquals(7.0, w[1].end, 1e-9)
    }

    @Test fun showsAFewWordsAtATime() {
        val t = LyricsTimeline.fromLrc(Demo.LYRICS, 48.0)!!
        assertTrue(t.phrases.all { it.words.size in 1..4 })
        assertTrue(t.phrases.zipWithNext().all { (a, b) -> a.end <= b.start + 1e-9 })
        assertEquals(-1, t.find(0.0)); assertEquals(0, t.find(3.01)); assertEquals(-1, t.find(26.0))
        val icons = t.phrases.flatMap { it.words }.filter { it.icon != null }
        assertTrue(icons.size in 2..6 && icons.zipWithNext().all { (a, b) -> b.start - a.start >= 7 })
        assertEquals(WordIcon.HEART, WordIcon.of("Heart,")); assertNull(WordIcon.of("table"))
    }

    @Test fun findsTwoColours() {
        val two = Palette.extract(IntArray(4096) { if (it % 5 == 0) 0xFF143CE6.toInt() else 0xFFE11E1E.toInt() })
        assertTrue(two.a shr 16 and 255 > 200 && two.b and 255 > 200)
        val one = Palette.extract(IntArray(4096) { 0xFF1EC83C.toInt() })
        assertTrue(Palette.hueDistance(Palette.toHsv(one.a).first, Palette.toHsv(one.b).first) > 30)
        assertTrue(Palette.luminance(Palette.forText(0xFF0000C8.toInt())) >= 0.3)
    }

    @Test fun picksTheRightLyrics() {
        fun e(artist: String, d: Double, text: String) = LyricsFinder.Entry("Third", artist, d, text)
        val list = listOf(e("Band", 240.0, "long"), e("Band", 181.0, "right"), e("Nobody", 180.0, "wrong"))
        assertEquals("right", LyricsFinder.best(list, "Third", "Band", 180.0))
        assertNull(LyricsFinder.best(list, "Fourth", "Band", 180.0))
        assertEquals("Song", LyricsFinder.cleanTitle("Song (feat. X) - Remastered 2011"))
        assertEquals("Song (Part 2)", LyricsFinder.cleanTitle("Song (Part 2)"))
        assertEquals("Some Band", LyricsFinder.cleanArtist("Some Band - Topic"))
    }
}
