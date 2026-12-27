/// What the graphics chip runs. It is compiled when the app starts, so that the app can be built without any extra tools.
/// All numbers arrive as groups of four, which look the same on both sides.
enum Shaders {
    static let source = """
    #include <metal_stdlib>
    using namespace metal;

    constexpr sampler fine(filter::linear, mip_filter::linear, s_address::repeat, t_address::clamp_to_edge, max_anisotropy(8));
    constexpr sampler flat(filter::linear, mip_filter::linear, address::clamp_to_edge);
    constexpr sampler sharp(filter::linear, address::clamp_to_edge);

    struct Spot { float4 at [[position]]; float2 p; float2 q; };        // p: the place in points from the top left; q: -1 to 1 across the shape

    // One rectangle. box[0]: size of the screen; box[1]: its middle and half its size
    vertex Spot sheet(uint i [[vertex_id]], constant float4 *box [[buffer(0)]]) {
        Spot v;
        v.q = float2(i & 1 ? 1 : -1, i & 2 ? 1 : -1);
        v.p = box[1].xy + v.q * box[1].zw;
        v.at = float4(v.p.x / box[0].x * 2 - 1, 1 - v.p.y / box[0].y * 2, 0, 1);
        return v;
    }

    float soft(float x) { x = saturate(x); return x * x * (3 - 2 * x); }

    // ---- pictures ----

    // u[0]: screen, size of the picture; u[1]: zoom, cosine and sine of the turn, beat; u[2]: how far it is moved
    fragment float4 picture(Spot v [[stage_in]], constant float4 *u [[buffer(0)]], texture2d<float> image [[texture(0)]]) {
        float2 size = u[0].xy, img = u[0].zw, d = v.p - size / 2 - u[2].xy;
        d = float2(d.x * u[1].y + d.y * u[1].z, d.y * u[1].y - d.x * u[1].z) / u[1].x;
        float fit = max(size.x / img.x, size.y / img.y);
        float3 c = image.sample(flat, 0.5 + d / (img * fit)).rgb;
        float r = length((v.p / size - 0.5) / 0.78), a = saturate((r - 0.55) / 0.45) * 0.47 * 0.7 * u[1].w;
        return float4(mix(c, float3(0.784, 0.843, 1), a), 1);
    }

    // ---- planets ----

    // Where a direction is on a map that is wrapped around a ball. The map's seam would otherwise show as a line.
    float4 around(texture2d<float> map, float3 n, float3 rx, float3 ry, float3 rz) {
        float3 l = float3(dot(rx, n), dot(ry, n), dot(rz, n));
        float2 at = float2(atan2(l.x, l.z) / (2 * M_PI_F) + 0.5, 0.5 - asin(clamp(l.y, -1.0, 1.0)) / M_PI_F);
        float2 dx = dfdx(at), dy = dfdy(at);
        dx.x -= round(dx.x); dy.x -= round(dy.x);
        return map.sample(fine, at, gradient2d(dx, dy));
    }

    // One large planet, seen from far away.
    // u[0]: screen, middle of the ball; u[1]: radius, size of a pixel, 1 for the Sun, strength of the rim; u[2]: sunlight, darkness of the night side
    // u[3...5]: how the ball is turned; u[6]: zoom, moved x and y, sky moved; u[7]: colour of the air, beat; u[8]: three widths of the rim, brightness of the rings
    // u[9]: where the light comes from on the screen, 1 with city lights; u[10]: axis of the rings
    fragment float4 planet(Spot v [[stage_in]], constant float4 *u [[buffer(0)]], texture2d<float> stars [[texture(0)]], texture2d<float> map [[texture(1)]],
                           texture2d<float> night [[texture(2)]], texture2d<float> ring [[texture(3)]]) {
        float2 size = u[0].xy;
        float3 c = stars.sample(flat, (v.p - float2(u[6].w, 0) + 0.02 * size) / (1.04 * size)).rgb;
        float2 p = (v.p - size / 2 - u[6].yz) / u[6].x + size / 2 - u[0].zw;
        float r = u[1].x, far = length(p), inside = 1e9;
        float2 e = p / r;
        float e2 = dot(e, e);
        float z = sqrt(max(0.0, 1 - e2));
        float3 n = e2 < 1 ? float3(e.x, -e.y, z) : float3(normalize(float2(e.x, -e.y)), 0);
        float cover = saturate((r - far) / u[1].y + 0.5);
        float3 skin = around(map, n, u[3].xyz, u[4].xyz, u[5].xyz).rgb;
        float light = u[1].z > 0.5 ? 1 : min(1.0, u[2].w + max(0.0, dot(n, u[2].xyz)));
        float3 lit = skin * light;
        if (u[9].z > 0.5) lit = min(float3(1), lit + around(night, n, u[3].xyz, u[4].xyz, u[5].xyz).rgb);
        if (cover > 0) { c = mix(c, lit, cover); inside = z; }
        if (u[8].w > 0) {
            // The rings lie in a plane through the middle of the ball.
            float zz = -(u[10].x * e.x - u[10].y * e.y) / u[10].z, far3 = length(float3(e.x, -e.y, zz)), t = (far3 - 1.24) / 1.03;
            float w = fwidth(t);
            if (t > -w && t < 1 + w && (inside > 1e8 || zz > z)) {
                float4 k = ring.sample(flat, float2(saturate(t), 0.5));
                float edge = saturate(t / w + 0.5) * saturate((1 - t) / w + 0.5);
                c = c * (1 - k.a * edge) + k.rgb * u[8].w * edge;
            }
        }
        // The light at the edge of the ball: thin air that the sun shines through, or the Sun's own glow
        float o = far - r, near = u[8].x, wide = u[8].y, in = u[8].z;
        if (o > -in * 6) {
            bool sun = u[1].z > 0.5;
            float day = sun ? 1 : soft((dot(p, u[9].xy) / max(far, 1.0) + 0.30) / 1.05), white, glow;
            if (o >= 0) { white = exp(-o / near); glow = 0.85 * exp(-o / (near * 2.2)) + 0.30 * exp(-o / wide); }
            else { white = 0.8 * exp(o / (near * 0.8)); glow = 0.62 * exp(o / in) + 0.35 * exp(o / (near * 2)); }
            if (sun) { if (o < 0) glow = 0.22 * exp(o / in) + 0.78 * exp(o / (near * 0.7)); white *= 0.5; }
            float a = saturate(glow * day), t = saturate(white * day * 0.85);
            float3 air = mix(u[7].rgb, float3(1), t) * a;
            c = c * (1 - a * u[1].w) + air * u[1].w;
            c = c * (1 - a * u[7].w) + air * u[7].w;
        }
        return float4(saturate(c), 1);
    }

    struct Deep { float4 colour [[color(0)]]; float depth [[depth(any)]]; };

    // The camera of the solar system. u[0]: screen, lens, size of a pixel; u[1]: where it is; u[2...4]: ahead, right, up
    float3 look(float2 p, constant float4 *u) { return normalize(u[2].xyz * u[0].z + u[3].xyz * (p.x - u[0].x / 2) - u[4].xyz * (p.y - u[0].y / 2)); }

    // One of its balls. u[5]: middle and radius; u[6...8]: how it is turned; u[9].x: 1 for the Sun
    fragment Deep ball(Spot v [[stage_in]], constant float4 *u [[buffer(0)]], texture2d<float> map [[texture(0)]]) {
        float3 d = look(v.p, u), to = u[5].xyz - u[1].xyz;
        float b = dot(to, d), off = sqrt(max(0.0, dot(to, to) - b * b)), r = u[5].w;
        float px = max(b, 0.01) / u[0].z * u[0].w, cover = saturate((r - off) / px + 0.5);
        float t = b - sqrt(max(0.0, r * r - off * off));
        float3 at = u[1].xyz + d * t, n = normalize(at - u[5].xyz), skin = around(map, n, u[6].xyz, u[7].xyz, u[8].xyz).rgb;
        if (cover <= 0 || b <= 0) discard_fragment();
        float3 light = u[9].x > 0.5 ? float3(1) : min(float3(1), float3(0.376, 0.376, 0.408) + max(0.0, dot(n, normalize(-at))));
        Deep o; o.colour = float4(skin * light * cover, cover); o.depth = saturate(t / 400); return o;
    }

    // Rings around one ball. u[5]: middle and radius; u[6]: axis, brightness
    fragment Deep rings(Spot v [[stage_in]], constant float4 *u [[buffer(0)]], texture2d<float> ring [[texture(0)]]) {
        float3 d = look(v.p, u);
        float t = dot(u[5].xyz - u[1].xyz, u[6].xyz) / dot(d, u[6].xyz);
        float s = (length(u[1].xyz + d * t - u[5].xyz) / u[5].w - 1.24) / 1.03, w = max(fwidth(s), 1e-5);
        float4 k = ring.sample(flat, float2(saturate(s), 0.5));
        if (t <= 0 || s < -w || s > 1 + w) discard_fragment();
        float edge = saturate(s / w + 0.5) * saturate((1 - s) / w + 0.5);
        Deep o; o.colour = float4(k.rgb * u[6].w * edge, k.a * edge); o.depth = saturate(t / 400); return o;
    }

    // The orbits. u[5].x: how clear they are; u[6...8]: how far out each one is
    fragment Deep orbits(Spot v [[stage_in]], constant float4 *u [[buffer(0)]]) {
        float3 d = look(v.p, u);
        float t = -u[1].y / d.y, r = length(u[1].xz + d.xz * t), w = max(fwidth(r), 1e-5), a = 0;
        if (t <= 0 || r > 32) discard_fragment();
        for (int i = 0; i < 9; i++) {
            float o = u[6 + i / 4][i % 4];
            a += saturate((max(0.035, w * 0.5) - abs(r - o)) / w + 0.5) * min(1.0, 0.07 / w);
        }
        if (a <= 0.002) discard_fragment();
        Deep o; o.colour = float4(float3(0.588, 0.686, 0.863) * 0.588 * u[5].x * min(a, 1.0), 0); o.depth = saturate(t / 400); return o;
    }

    // The light around the Sun of the solar system. u[0].x: strength
    fragment float4 shine(Spot v [[stage_in]], constant float4 *u [[buffer(0)]]) {
        float d = length(v.q), edge = saturate(1 - d);
        float a = saturate((0.95 * exp(-max(0.0, d - 0.16) * 9) + 0.22 * exp(-d * 2.4)) * edge * (2 - edge)) * u[0].x;
        return float4(float3(1, 0.647, 0.275) * a, a);
    }

    // ---- stars ----

    // A sky that turns slowly. u[0]: screen, side of the pictures; u[1]: cosine and sine of the turn, strength of the two layers of bright stars
    fragment float4 starry(Spot v [[stage_in]], constant float4 *u [[buffer(0)]], texture2d<float> sky [[texture(0)]], texture2d<float> one [[texture(1)]], texture2d<float> two [[texture(2)]]) {
        float2 d = v.p - u[0].xy / 2, at = float2(d.x * u[1].x + d.y * u[1].y, d.y * u[1].x - d.x * u[1].y) / u[0].z + 0.5;
        float4 a = one.sample(flat, at) * u[1].z, b = two.sample(flat, at) * u[1].w;
        float3 c = sky.sample(flat, at).rgb;
        c = c * (1 - a.a) + a.rgb;
        c = c * (1 - b.a) + b.rgb;
        return float4(c, 1);
    }

    // A shooting star. u[0]: strength; q.x runs along it, the head is at 1
    fragment float4 meteor(Spot v [[stage_in]], constant float4 *u [[buffer(0)]]) {
        float2 d = v.p - u[1].xy;
        float along = dot(d, u[2].xy), off = abs(d.x * u[2].y - d.y * u[2].x), back = saturate(1 + along / u[1].z);
        if (along > u[1].w * 3) return float4(0);
        float a = along <= 0 ? back * back * exp(-off * off / (u[1].w * u[1].w * (0.15 + back * 0.85))) : 0;
        float head = exp(-dot(d, d) / (u[1].w * u[1].w * 5));
        a = saturate(a + head) * u[0].x;
        return float4(mix(float3(0.62, 0.78, 1), float3(1), saturate(back * back + head)) * a, a);
    }

    // ---- putting it together ----

    // Soft in one direction. u[0].xy: one step; u[0].z: width of the bell curve in steps
    fragment float4 blur(Spot v [[stage_in]], constant float4 *u [[buffer(0)]], texture2d<float> image [[texture(0)]]) {
        float2 at = v.q * float2(0.5, 0.5) + 0.5;
        float4 sum = float4(0); float all = 0;
        for (int i = -14; i <= 14; i++) {
            float x = i * u[0].z / 5, k = exp(-0.5 * x * x / (u[0].z * u[0].z));
            sum += image.sample(sharp, at + u[0].xy * x) * k; all += k;
        }
        return sum / all;
    }

    // The old and the new picture, the colour filter and the darkness behind the words.
    // u[0]: screen, how far the new one has come, strength of everything; u[1]: saturation, contrast, lifted blacks, share of two colours; u[2]: tint, strength
    // u[3]: colour of the middle tones, brightness; u[4]: colour of the bright tones; u[5]: middle and reach of the darkness; u[6]: how dark, how dark at the top, 1 when the filter is for the old and for the new one
    float3 grade(float3 c, constant float4 *u) {
        float light = dot(c, float3(0.299, 0.587, 0.114));
        float3 plain = mix(float3(light), c, u[1].x) * u[2].rgb, two = mix(u[3].rgb * saturate(light * 2), u[4].rgb, saturate(light * 2 - 1));
        float3 made = mix(plain, two, u[1].w);
        made = (made - 0.32) * u[1].y + 0.32 + u[1].z * (1 - made);
        return saturate(mix(c, made, u[2].a) * u[3].a);
    }
    fragment float4 finish(Spot v [[stage_in]], constant float4 *u [[buffer(0)]], texture2d<float> old [[texture(0)]], texture2d<float> now [[texture(1)]]) {
        float2 at = v.p / u[0].xy;
        float3 a = old.sample(sharp, at).rgb, b = now.sample(sharp, at).rgb;
        if (u[6].z > 0.5) a = grade(a, u);
        if (u[6].w > 0.5) b = grade(b, u);
        float3 c = mix(a, b, u[0].z);
        float2 d = (v.p - u[5].xy) / max(u[5].zw, float2(1));
        float t = length(d), k = t < 0.5 ? 1 : saturate(1 - (t - 0.5) * 2);
        c *= 1 - u[6].x * k * k * (3 - 2 * k);
        c *= 1 - u[6].y * saturate(1 - at.y / 0.4);
        return float4(c * u[0].w, 1);
    }

    // ---- specks and the round visualizer ----

    struct Mote { float4 at [[position]]; float2 q; float alpha [[flat]]; };
    vertex Mote motes(uint i [[vertex_id]], uint n [[instance_id]], constant float4 *box [[buffer(0)]], constant float4 *all [[buffer(1)]]) {
        Mote v;
        v.q = float2(i & 1 ? 1 : -1, i & 2 ? 1 : -1);
        float2 p = all[n].xy + v.q * all[n].z;
        v.at = float4(p.x / box[0].x * 2 - 1, 1 - p.y / box[0].y * 2, 0, 1);
        v.alpha = all[n].w;
        return v;
    }
    fragment float4 mote(Mote v [[stage_in]], constant float4 *u [[buffer(0)]]) {
        float d = length(v.q), a;
        if (d >= 1) return float4(0);
        if (d < 0.22) a = mix(1.0, 0.882, d / 0.22); else if (d < 0.48) a = mix(0.882, 0.431, (d - 0.22) / 0.26);
        else if (d < 0.76) a = mix(0.431, 0.11, (d - 0.48) / 0.28); else a = mix(0.11, 0.0, (d - 0.76) / 0.24);
        a *= v.alpha * u[0].w;
        return float4(u[0].rgb * a, a);
    }

    struct Bar { float4 at [[position]]; float2 q; float hue [[flat]]; };
    // box[1]: middle of the ring, where the bars begin, half the width of a bar; box[2].x: reach of the glow. all: direction, length, colour
    vertex Bar bars(uint i [[vertex_id]], uint n [[instance_id]], constant float4 *box [[buffer(0)]], constant float4 *all [[buffer(1)]]) {
        Bar v;
        float wide = box[2].x, side = i & 1 ? 1 : -1;
        uint k = i / 2;                                                       // four steps outwards
        float start = box[1].z + box[1].w, d = k == 0 ? start - wide : k == 1 ? start : k == 2 ? start + all[n].z : start + all[n].z + wide;
        v.q = float2(side, k == 0 ? -1 : k == 3 ? 1 : 0);
        float2 way = all[n].xy, p = box[1].xy + way * d + float2(-way.y, way.x) * side * wide;
        v.at = float4(p.x / box[0].x * 2 - 1, 1 - p.y / box[0].y * 2, 0, 1);
        v.hue = all[n].w;
        return v;
    }
    // u[0]: first colour, strength of the glow; u[1]: second colour, strength of everything
    fragment float4 bar(Bar v [[stage_in]], constant float4 *u [[buffer(0)]]) {
        float d = length(v.q), solid = saturate((0.36 - d) / 0.09), halo = 0.42 * u[0].w * pow(saturate(1 - d / 0.97), 2.2);
        float3 c = mix(u[0].rgb, u[1].rgb, v.hue);
        float a = saturate(solid + halo * (1 - solid)) * u[1].w;
        return float4(mix(c, float3(1), 0.35 * solid) * a, a);
    }
    fragment float4 halo(Spot v [[stage_in]], constant float4 *u [[buffer(0)]]) {
        float t = saturate((length(v.q) - 0.36) / 0.64), a = pow(1 - t, 2.6) * 0.8 * u[1].w;
        return float4(mix(u[0].rgb, u[1].rgb, saturate(0.5 - v.q.y / 2)) * a, a);
    }
    // The disc in the middle. u[0]: middle, radius, size of a pixel; u[1]: 0 a cover, 1 a planet, 2 the Sun, then cosine and sine of the turn, darkness;
    // u[2]: colour of the edge, strength of everything; u[3...5]: how the ball is turned
    fragment float4 disc(Spot v [[stage_in]], constant float4 *u [[buffer(0)]], texture2d<float> image [[texture(0)]]) {
        float2 e = (v.p - u[0].xy) / u[0].z;
        float far = length(e), cover = saturate((1 - far) * u[0].z / u[0].w + 0.5);
        float3 n = far < 1 ? float3(e.x, -e.y, sqrt(1 - far * far)) : float3(e.x / far, -e.y / far, 0), c;
        float3 globe = around(image, n, u[3].xyz, u[4].xyz, u[5].xyz).rgb;
        if (u[1].x < 0.5) c = image.sample(flat, float2(e.x * u[1].y + e.y * u[1].z, e.y * u[1].y - e.x * u[1].z) * 0.5 + 0.5).rgb;
        else c = u[1].x > 1.5 ? globe : globe * min(float3(1), float3(0.118, 0.118, 0.133) + max(0.0, dot(n, normalize(float3(-0.45, 0.38, 0.85)))) + 0.275 * max(0.0, dot(n, normalize(float3(-0.1, 0.1, 1)))));
        c *= 1 - u[1].w;
        float line = saturate(1.2 - abs(far * u[0].z - u[0].z - 1.2) / u[0].w * u[0].w + 0.5) * 0.47;
        float a = max(cover, line);
        c = mix(c * cover, u[2].rgb, line);
        return float4(c * (cover > line ? 1 : line / max(line, 0.001)) * u[2].w, a * u[2].w);
    }

    // ---- the Fisheye words ----

    struct Bent { float4 at [[position]]; float2 uv; };
    vertex Bent bent(uint i [[vertex_id]], constant float4 *points [[buffer(1)]]) { Bent v; v.at = float4(points[i].xy, 0, 1); v.uv = points[i].zw; return v; }
    fragment float4 word(Bent v [[stage_in]], constant float4 *u [[buffer(0)]], texture2d<float> image [[texture(0)]]) { return image.sample(flat, v.uv) * u[0].x; }

    // ---- the light at the edges of the screen ----

    float behind(float p, float head) { return fract(head - p); }
    // Full at the head, a long soft tail behind it, and a short soft front
    float tail(float b, float length) { if (b > 0.965) return soft(1 - (1 - b) / 0.035); float x = max(0.0, 1 - b / length); return x * x; }
    float ends(float x) { return x <= 0 || x >= 1 ? 0 : soft(x / 0.24) * soft((1 - x) / 0.42); }

    // u[0]: screen, radius of the corners, how deep the light goes; u[1]: first colour, balance; u[2]: second colour, mode; u[3]: where the light is, how much it travels, waves, bass
    // u[4]: thickness, length of the halo, strength of the line and of the halo
    fragment float4 edge(Spot v [[stage_in]], constant float4 *u [[buffer(0)]]) {
        float w = u[0].x, h = u[0].y, corner = u[0].z, r = u[0].w;
        float dx = min(v.p.x, w - v.p.x), dy = min(v.p.y, h - v.p.y), d = min(dx, dy);
        if (dx < corner && dy < corner) d = corner - length(float2(corner - dx, corner - dy));
        d = max(d, 0.0);
        // How far around the border this is, clockwise from the top left. Corners count as arcs.
        float arc = M_PI_F / 2 * r, top = w - 2 * r, side = h - 2 * r, all = 2 * top + 2 * side + 4 * arc, x = v.p.x, y = v.p.y, s;
        bool upper = y < h / 2, right = x > w / 2;
        if (x >= r && x <= w - r) s = upper ? x - r : top + side + 2 * arc + (w - r - x);
        else if (y >= r && y <= h - r) s = right ? top + arc + (y - r) : 2 * top + side + 3 * arc + (h - r - y);
        else if (right) s = upper ? top + r * atan2(x - (w - r), r - y) : top + arc + side + r * atan2(y - (h - r), x - (w - r));
        else s = upper ? 2 * top + 2 * side + 3 * arc + r * atan2(r - y, r - x) : 2 * top + side + 2 * arc + r * atan2(r - x, y - (h - r));
        float p = s / all, lap = u[3].x, travel = soft(u[3].y), wave = u[3].z * 2 * M_PI_F, bass = u[3].w, balance = u[1].w, mode = u[2].w;
        float level = 1, second = saturate(0.5 + 0.5 * cos(4 * M_PI_F * (p - lap)) + (0.5 - balance) * 1.25), thin = 1;
        if (mode > 2.5) {                                                    // Liquid
            float e = behind(p, lap) / 0.66, k = ends(e);
            float ripple = 0.5 + 0.26 * sin(e * 25 + wave) + 0.16 * sin(e * 41 - wave * 0.62 + 1.3) + 0.08 * sin(e * 69 + wave * 1.7 + 4);
            float bulge = pow(saturate(0.5 + 0.5 * sin(e * 19 + wave * 0.8 + 2)), 3.0);
            float thick = (0.13 + 0.50 * ripple * ripple * (1.6 - 0.6 * ripple) + 0.44 * bass * (0.20 + 0.80 * bulge)) * (0.30 + 0.70 * k);
            thin = 1 / clamp(0.30 + (thick - 0.30) * travel, 0.05, 1.0);
            level = mix(1.0, k, travel);
            second = mix(second, soft((e - balance + 0.30 + 0.05 * sin(wave + e * 9)) / 0.60), travel);
        } else if (mode > 1.5) {                                             // Split
            float one = tail(behind(p, lap), 0.14 + 0.24 * balance), two = tail(behind(p, lap + 0.5), 0.38 - 0.24 * balance);
            level = mix(1.0, 0.05 + 0.95 * max(one, two), travel);
            second = mix(second, (two + 0.001) / (one + two + 0.002), travel);
        } else if (mode > 0.5) {                                             // Chase
            float b = behind(p, lap);
            level = mix(1.0, 0.05 + 0.95 * tail(b, 0.46), travel);
            second = mix(second, soft((b / 0.46 - balance + 0.25) / 0.5) * (b < 0.5 ? 1 : 0), travel);
        }
        d *= thin;
        float line = saturate(1.5 - d / u[4].x) * u[4].z, fade = saturate(1 - d / r);
        float alpha = saturate(line + u[4].w * pow(2.0, -d / u[4].y) * fade * fade), white = alpha * line * 0.45;
        float4 c = float4(mix(u[1].rgb, u[2].rgb, second), 1) * level;
        float4 out = c * (alpha - white) + c.a * white;
        // Less than one step of brightness, which hides the steps in the faint part
        const float grid[16] = { 0, 8, 2, 10, 12, 4, 14, 6, 3, 11, 1, 9, 15, 7, 13, 5 };
        uint2 g = uint2(v.at.xy) & 3;
        out += (grid[g.y * 4 + g.x] / 16 - 0.5) / 255 * (out.a > 0.002 ? 1 : 0);
        return max(out, 0.0);
    }
    """
}
