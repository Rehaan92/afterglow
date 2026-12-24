package io.github.rehaan92.afterglow

import org.json.JSONArray
import org.json.JSONObject
import java.io.File
import java.io.IOException
import java.net.HttpURLConnection
import java.net.URL
import java.net.URLEncoder
import java.security.MessageDigest
import java.text.Normalizer
import kotlin.math.abs
import kotlin.math.roundToInt

data class Track(val title: String, val artist: String, val album: String) {
    /** Stable key for per-song settings; players disagree on album names, so it is left out. */
    val key get() = "$artist|$title".trim().lowercase()
}

/** Finds time-synced lyrics on LRCLIB (free, no account) and keeps them on the phone. Call from a worker thread. */
class LyricsFinder(private val folder: File) {
    /** Thrown when there is no connection, so the caller can try again later. */
    class Offline(cause: Throwable) : Exception(cause)

    fun find(track: Track, duration: Double): String? {
        val id = "${track.key}|${track.album.lowercase()}|${duration.roundToInt()}"
        val file = File(folder, MessageDigest.getInstance("SHA-256").digest(id.toByteArray()).joinToString("") { "%02x".format(it) }.take(32) + ".lrc")
        // "No lyrics" (an empty file) is only remembered for a few days: people add new ones all the time.
        if (file.exists() && (file.length() > 0 || System.currentTimeMillis() - file.lastModified() < MISSING_DAYS * 86_400_000L))
            return file.readText().ifEmpty { null }
        val lrc = try { fetch(track, duration) } catch (e: IOException) { throw Offline(e) }
        runCatching { folder.mkdirs(); file.writeText(lrc ?: "") }
        return lrc
    }

    private fun fetch(track: Track, duration: Double): String? {
        // 1. Exact match on title, artist, album and duration.
        if (duration > 0 && track.artist.isNotEmpty()) {
            get("get?track_name=${esc(track.title)}&artist_name=${esc(track.artist)}&album_name=${esc(track.album)}&duration=${duration.roundToInt()}")
                ?.let { entry(JSONObject(it)).synced }?.let { return it }
        }
        // 2. Search with a tidied title, then accept the closest version of the same song.
        val title = cleanTitle(track.title); val artist = cleanArtist(track.artist)
        best(search(title, artist), title, artist, duration)?.let { return it }
        // 3. Video apps put "Artist - Title" in the title field.
        val dash = title.indexOf(" - ")
        if (dash <= 0) return null
        val a = title.substring(0, dash).trim(); val t = title.substring(dash + 3).trim()
        return best(search(t, a), t, a, duration)
    }

    private fun search(title: String, artist: String): List<Entry> {
        val list = JSONArray(get("search?track_name=${esc(title)}&artist_name=${esc(artist)}") ?: return emptyList())
        return (0 until list.length()).map { entry(list.getJSONObject(it)) }
    }

    private fun entry(o: JSONObject): Entry {
        fun text(name: String) = if (o.isNull(name)) null else o.optString(name).ifBlank { null }
        return Entry(text("trackName"), text("artistName"), if (o.isNull("duration")) null else o.optDouble("duration"), text("syncedLyrics"))
    }

    /** Null when the song is unknown; IOException when the service can't be reached. */
    private fun get(path: String): String? {
        val c = URL("https://lrclib.net/api/$path").openConnection() as HttpURLConnection
        try {
            c.connectTimeout = 10_000; c.readTimeout = 12_000
            c.setRequestProperty("User-Agent", "Afterglow-Android/1.0")
            return when (val code = c.responseCode) {
                200 -> c.inputStream.bufferedReader().readText()
                400, 404 -> null
                else -> throw IOException("LRCLIB answered $code")
            }
        } finally { c.disconnect() }
    }

    data class Entry(val title: String?, val artist: String?, val duration: Double?, val synced: String?)

    companion object {
        private const val MISSING_DAYS = 3
        private val bracketed = Regex("""\s*[(\[][^)\]]*\b(feat|ft|with|official|video|audio|lyrics?|visuali[sz]er|remaster(ed)?|explicit|clean|hd|hq|4k|mv)\b[^)\]]*[)\]]""", RegexOption.IGNORE_CASE)
        private val suffix = Regex("""\s+-\s+((\d{4}\s+)?remaster(ed)?(\s+\d{4})?|single version|album version|radio edit|mono|stereo|bonus track).*$""", RegexOption.IGNORE_CASE)
        private val featuring = Regex("""\s+(feat\.?|ft\.?)\s+.*$""", RegexOption.IGNORE_CASE)

        fun cleanTitle(s: String) = s.replace(bracketed, "").replace(suffix, "").replace(featuring, "").trim()
        fun cleanArtist(s: String) = s.replace(featuring, "").trim().removeSuffix(" - Topic").removeSuffix("VEVO").split(',', ';')[0].trim()

        private fun simple(s: String) = Normalizer.normalize(s, Normalizer.Form.NFD).filter { it.isLetterOrDigit() }.lowercase()
        private fun esc(s: String) = URLEncoder.encode(s, "UTF-8")

        fun best(entries: List<Entry>, title: String, artist: String, duration: Double): String? {
            val t = simple(title); val a = simple(artist)
            return entries.filter { e ->
                val et = simple(cleanTitle(e.title ?: "")); val ea = simple(e.artist ?: "")
                e.synced != null && t.isNotEmpty() && et.isNotEmpty() && (t in et || et in t) &&
                    (a.isEmpty() || a in ea || (ea.isNotEmpty() && ea in a)) &&
                    // A different length usually means a different edit, whose timing would be wrong.
                    (duration <= 0 || e.duration == null || abs(e.duration - duration) <= 4)
            }.minByOrNull { e -> if (duration > 0 && e.duration != null) abs(e.duration - duration) else 0.0 }?.synced
        }
    }
}
