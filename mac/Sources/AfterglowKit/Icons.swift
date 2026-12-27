import AppKit
import CoreText

/// Simple solid icons, drawn for this app on a 24 by 24 grid. Each is a list of parts, added in order or, after a minus, cut out:
/// o x y r is a disc, e x y rx ry an oval, r x y w h corner a box, l x1 y1 x2 y2 thick a round-ended line, s x y r1 r2 n a star,
/// p a filled path, w thick a path drawn as a line. "*n" repeats a part around the middle and "|" also draws its mirror image.
enum IconShapes {
    /// Marks the name of an icon where an emoji could be.
    static let mark: Character = "#"

    private static let drawings: [String: String] = Dictionary(uniqueKeysWithValues: """
        person: o 12 7 4.4; p M3.5 22 C3.5 15.5 7 13 12 13 S20.5 15.5 20.5 22 Z
        people: o 8 8 3.6; o 17 9 3; p M1.5 21 C1.5 15 4 13 8 13 S14.5 15 14.5 21 Z; p M15.8 21 C15.9 17.5 15.2 15.2 14.2 13.9 C15 13.4 16 13.2 17 13.2 C20.5 13.2 22.5 15.3 22.5 21 Z
        runner: o 14 3.4 2.4; w 2.6 M12.6 8 L11.4 14 L14.8 17 L15.6 22 M11.4 14 L9.4 18 L5.6 20.6 M12.4 8.4 L8 9.6 L6.6 13.4 M13 8.6 L15.6 11.8 L19.2 12.2
        eye: p M1 12 C4 6.5 8 4.5 12 4.5 S20 6.5 23 12 C20 17.5 16 19.5 12 19.5 S4 17.5 1 12 Z; - o 12 12 5; o 12 12 2.8
        house: p M12 2.5 L23 12.2 H19.8 V21.5 H4.2 V12.2 H1 Z; - r 9.8 14.5 4.4 7.5 0.6
        shirt: p M8 3 C9 5.2 15 5.2 16 3 L22.5 6.2 L20.3 11.5 L17.8 10.6 V21.5 H6.2 V10.6 L3.7 11.5 L1.5 6.2 Z
        dress: p M8.5 1.5 L9.5 5 H14.5 L15.5 1.5 H17 L17.3 8 L15 11.5 L20.5 21.5 Q12 24 3.5 21.5 L9 11.5 L6.7 8 L7 1.5 Z
        shoe: p M1.5 8 C4 10.5 7.5 9.6 9 6.5 L16 13 C19 14 22.5 14.2 22.5 17.5 V18.5 H1.5 Z; r 1.5 19.5 21 2 0.8
        hat: e 12 17.5 11 3.2; p M6 17 L7 7 C7.2 4.5 9.5 5.8 12 5.8 S16.8 4.5 17 7 L18 17 Z; - r 6 13 12 1.6 0
        glasses: o 6.2 13 4.7; o 17.8 13 4.7; w 1.8 M10.5 12 Q12 10.8 13.5 12 M1.8 12 L3.6 7 M22.2 12 L20.4 7
        crown: p M2.5 19 L1.5 6.5 L7.5 11 L12 3.5 L16.5 11 L22.5 6.5 L21.5 19 Z; r 2.5 20 19 2.4 0.6
        ring: w 2.4 M12 9.2 A6.4 6.4 0 1 1 11.99 9.2 Z; p M8.5 1.5 H15.5 L18 4.4 L12 10.4 L6 4.4 Z
        diamond: p M6 3 H18 L23 9.5 L12 22 L1 9.5 Z; - w 0.9 M1 9.5 H23 M12 3 L8 9.5 L12 21.5 L16 9.5 L12 3
        bottle: r 9.6 1.5 4.8 3 0.8; p M10 5 H14 V8.5 C14 10 17 10.6 17 13.5 V21 Q17 22.5 15.5 22.5 H8.5 Q7 22.5 7 21 V13.5 C7 10.6 10 10 10 8.5 Z; - r 8.6 14.5 6.8 4.2 0.6
        glass: p M6 2 H18 C18.6 8.5 16.5 12.6 13 13.3 V19.6 H17 V22 H7 V19.6 H11 V13.3 C7.5 12.6 5.4 8.5 6 2 Z; - p M8 4 H16 L16.1 6.4 H7.9 Z
        cup: r 3 8 13.5 12.5 3; w 2 M16 11 H18 A3 3 0 0 1 18 17 H16; l 7 2.5 7 5.5 1.6; l 12 2.5 12 5.5 1.6
        food: r 3.8 2 1.5 7 0.7; r 6.25 2 1.5 7 0.7; r 8.7 2 1.5 7 0.7; p M3.8 7.5 H10.2 V9.6 A3.2 3.2 0 0 1 3.8 9.6 Z; l 7 11 7 21.4 2.2; p M16 2 C19.8 4 20.4 9.4 18.9 13.6 H16 Z; l 17.2 12 17.2 21.4 2.2
        cake: r 3 11.5 18 10 1.8; l 12 7.6 12 11.5 1.8; e 12 4.6 1.5 2.2; - w 1.3 M3 15.6 Q5.2 18 7.5 15.6 T12 15.6 T16.5 15.6 T21 15.6
        car: p M2 17.5 V12.8 C2 11.6 3 11 4.4 10.8 L6.5 6.6 C6.9 5.8 7.6 5.3 8.6 5.3 H15.4 C16.4 5.3 17.1 5.8 17.5 6.6 L19.6 10.8 C21 11 22 11.6 22 12.8 V17.5 Q22 18.5 21 18.5 H3 Q2 18.5 2 17.5 Z; | r 3.4 17 3.6 4 1; - p M7 10.6 L8.5 7.4 H15.5 L17 10.6 Z; - | o 5.6 14.2 1.4
        train: r 5 2 14 16 3.2; - | r 7 5 4.2 4.8 0.6; - | o 8.4 14 1.3; | l 8 18.8 5.2 21.6 1.7
        plane: p M12 1.2 C13.1 1.2 13.8 2.5 13.8 4.5 V8.8 L22.5 14.2 V16.6 L13.8 13.9 V18.8 L16.6 20.9 V22.6 L12 21.4 L7.4 22.6 V20.9 L10.2 18.8 V13.9 L1.5 16.6 V14.2 L10.2 8.8 V4.5 C10.2 2.5 10.9 1.2 12 1.2 Z
        rocket: p M12 1 C16 4 17.2 8.5 16.5 14 H7.5 C6.8 8.5 8 4 12 1 Z; | p M6.9 10.5 L3.2 15.5 V19.5 L7.6 16 Z; p M9.5 15.2 H14.5 L12 23 Z; - o 12 8.2 1.9
        boat: p M11.3 2 V14 H3.2 Z; p M13 5 L20 14 H13 Z; p M1.5 15.8 H22.5 L19.5 21 Q19 22 17.8 22 H6.2 Q5 22 4.5 21 Z
        suitcase: r 2 7 20 14.5 2; w 1.9 M8 7 V4.6 Q8 3 9.6 3 H14.4 Q16 3 16 4.6 V7; - r 2 12.8 20 1.3 0
        road: p M9 2 H15 L22 22 H2 Z; - r 11.3 3.6 1.4 3 0; - r 11.2 9.4 1.6 3.8 0; - r 11 16 2 4.4 0
        building: p M3 22 V8 H10.5 V22 Z; p M12 22 V2 H21 V22 Z; - r 5 10.4 3.4 1.8 0; - r 5 14 3.4 1.8 0; - r 5 17.6 3.4 1.8 0; - r 14 4.6 5 1.8 0; - r 14 8.2 5 1.8 0; - r 14 11.8 5 1.8 0; - r 14 15.4 5 1.8 0
        tower: p M11 1.5 H13 L13.6 8 H14.6 V10 H14 C14.8 15 16.8 19 19.8 22.5 H15.2 C14.5 20 13.4 18.8 12 18.8 S9.5 20 8.8 22.5 H4.2 C7.2 19 9.2 15 10 10 H9.4 V8 H10.4 Z; - r 8 14 8 1.1 0
        clocktower: p M12 0.8 L16 6 H8 Z; r 8 6.8 8 15.7 0.4; - o 12 11 2.6; - r 11 17 2 6 0; w 1 M12 9.4 V11 H13.2
        bridge: r 1 15.5 22 2 0.3; | r 6 4 2 18 0.4; w 1.2 M1 14.8 C3.5 13.5 5.5 10 7 5 C8.5 11 10 13.6 12 13.6 S15.5 11 17 5 C18.5 10 20.5 13.5 23 14.8
        pyramid: p M12 3 L23 21 H1 Z; - w 1 M12 3 L15.6 21
        temple: p M12 2 L22 7.5 H2 Z; r 2.5 8.6 19 1.8 0; | r 4 11.4 2.4 7.6 0; | r 8.6 11.4 2.4 7.6 0; r 2 20 20 2.2 0
        dome: o 12 9.5 5; p M12 0.8 L13.3 5.6 H10.7 Z; r 4.4 13 15.2 9.4 0.4; | r 1 7.6 2 14.8 0.6; - p M9.8 23 V17.6 A2.2 2.2 0 0 1 14.2 17.6 V23 Z
        mountain: p M1 21 L9 5.5 L13 12.6 L15.6 8.8 L23 21 Z; - p M8 8.9 L9.4 10.4 L10.6 9 L12 11.4 L9.8 13.6 L8.4 11.9 L6.6 13.2 L6 12.6 Z
        tree: p M12 1.5 L18.5 9.5 H15.6 L20.5 16.8 H3.5 L8.4 9.5 H5.5 Z; r 10.6 16 2.8 6.4 0.4
        leaf: p M20.5 2.5 C21.5 13 17 20 9 19.5 C4.5 19 3 15 4.5 11.5 C6.5 6.5 13 6.5 20.5 2.5 Z; - w 1.3 M3 21.5 C7 15.5 11.5 11.6 16 8.5; l 2.8 21.8 5.2 18.6 1.7
        flower: *6 o 12 6 3.7; o 12 12 4; - o 12 12 2.7
        sun: o 12 12 5; *8 l 12 1.8 12 4.2 2
        moon: o 12 12 9.8; - o 16.6 8.6 8
        star: s 12 12.8 11.4 5 5
        sparkle: p M11 2 Q12.2 10.8 21 12 Q12.2 13.2 11 22 Q9.8 13.2 1 12 Q9.8 10.8 11 2 Z; p M19 1.5 Q19.5 4.5 22.5 5 Q19.5 5.5 19 8.5 Q18.5 5.5 15.5 5 Q18.5 4.5 19 1.5 Z
        cloud: o 7 14.5 4.7; o 12.5 10.5 6; o 17.8 14.9 4.3; r 7 12 10.8 7.2 0
        rain: o 7.5 9.5 4; o 12.5 6.9 5.2; o 17 10 3.5; r 7.5 8 9.5 5.5 0; l 8 16.4 6.6 20 1.8; l 12.6 16.4 11.2 21.4 1.8; l 17.2 16.4 15.8 20 1.8
        umbrella: p M1.5 12 A10.5 10.5 0 0 1 22.5 12 Q20.5 10.4 18.6 12 Q16.8 10.4 15.2 12 Q13.6 10.4 12 12 Q10.4 10.4 8.8 12 Q7.2 10.4 5.4 12 Q3.5 10.4 1.5 12 Z; w 1.8 M12 11 V19.5 A2 2 0 0 1 8 19.5
        snow: *6 l 12 12 12 1.9 1.7; *6 w 1.5 M9.4 3.4 L12 6 L14.6 3.4
        bolt: p M13.5 1.5 L4 13.5 H10.5 L9 22.5 L20 9.5 H13 Z
        fire: p M12.5 1.5 C13.5 6 19.5 8.5 19.5 14.8 C19.5 19.5 16.2 22.5 12 22.5 S4.5 19.5 4.5 14.8 C4.5 11.5 6.3 9.5 7.6 7.8 C8 9.6 8.6 10.4 9.6 10.9 C9.6 7 10.3 4 12.5 1.5 Z; - p M12 20.7 C9.8 20.7 8.4 19.2 8.4 17.3 C8.4 15 10.6 14.1 11.6 12 C13.4 13.6 15.6 15 15.6 17.3 C15.6 19.2 14.2 20.7 12 20.7 Z
        drop: p M12 1.5 C15.5 7 19 10.6 19 15.2 A7 7 0 0 1 5 15.2 C5 10.6 8.5 7 12 1.5 Z
        wave: w 2.8 M1.8 8 Q4.4 4.4 7 8 T12 8 T17 8 T22.2 8; w 2.8 M1.8 13.4 Q4.4 9.8 7 13.4 T12 13.4 T17 13.4 T22.2 13.4; w 2.8 M1.8 18.8 Q4.4 15.2 7 18.8 T12 18.8 T17 18.8 T22.2 18.8
        smoke: w 2.6 M2 7.5 H13 A2.8 2.8 0 1 0 10.4 3.8 M2 12.4 H18.6 A2.7 2.7 0 1 0 16 8.8 M2 17.2 H12.4 A2.5 2.5 0 1 1 10.2 20.6
        globe: o 12 12 10.5; - w 1.2 M12 1.5 A5 10.5 0 0 1 12 22.5 A5 10.5 0 0 1 12 1.5 M1.5 12 H22.5 M3 7 H21 M3 17 H21
        pin: p M12 1.5 A7.6 7.6 0 0 1 19.6 9.1 C19.6 14 15 17.5 12 22.5 C9 17.5 4.4 14 4.4 9.1 A7.6 7.6 0 0 1 12 1.5 Z; - o 12 9 2.9
        flag: l 5 2.6 5 21.6 2.2; p M6.5 3 C10 1.2 13 5.2 21 3 V13.5 C13 15.7 10 11.7 6.5 13.5 Z
        heart: p M12 21.5 C5 16 1.5 12.4 1.5 8.2 C1.5 4.9 4 2.8 6.9 2.8 C9 2.8 11 3.9 12 6 C13 3.9 15 2.8 17.1 2.8 C20 2.8 22.5 4.9 22.5 8.2 C22.5 12.4 19 16 12 21.5 Z
        heartbreak: p M12 21.5 C5 16 1.5 12.4 1.5 8.2 C1.5 4.9 4 2.8 6.9 2.8 C9 2.8 11 3.9 12 6 C13 3.9 15 2.8 17.1 2.8 C20 2.8 22.5 4.9 22.5 8.2 C22.5 12.4 19 16 12 21.5 Z; - w 1.6 M12.4 3 L9.8 9 L13.8 12 L11 17.4 L12.2 23
        hand: l 7 12 7 5.4 2.7; l 10.4 11 10.4 3 2.7; l 13.8 11 13.8 3.4 2.7; l 17.1 12 17.1 5.8 2.7; r 5.7 9.6 12.75 12.4 5; l 8.4 17.4 3.2 12.8 2.7
        footprints: e 7 7 3.3 4.7; e 7.4 14.5 2.3 2.4; e 16.8 11.6 3.3 4.7; e 16.4 19.1 2.3 2.4
        lips: p M1.5 11.5 C5 8.5 7 5.8 9 5.8 C10.3 5.8 11 6.6 12 6.6 S13.7 5.8 15 5.8 C17 5.8 19 8.5 22.5 11.5 C19.5 16.5 16 19 12 19 S4.5 16.5 1.5 11.5 Z; - p M4.6 11.6 C8 10.6 10 11.3 12 11.3 S16 10.6 19.4 11.6 C16.5 12.8 14.2 13.2 12 13.2 S7.5 12.8 4.6 11.6 Z
        smile: o 12 12 10.5; - | o 8.2 9 1.6; - p M6.2 13.5 H17.8 A5.8 5.2 0 0 1 6.2 13.5 Z
        sad: o 12 12 10.5; - | o 8.2 9.4 1.6; - w 1.9 M7.6 17.6 Q12 13 16.4 17.6
        tear: o 12 12 10.5; - | o 8.2 9.4 1.6; - w 1.9 M8.4 18 Q12 14.4 15.6 18; - p M17.6 12 C19 14 19.8 15 19.8 16.4 A2.2 2.2 0 0 1 15.4 16.4 C15.4 15 16.2 14 17.6 12 Z
        sleep: w 2.6 M3 5 H11 L3 14 H11; w 2.2 M14 11.5 H20.5 L14 19.5 H20.5
        skull: o 12 10 8.7; r 7.5 14 9 8 1.6; - | o 8.6 10.6 2.3; - p M12 13 L13.3 15.6 H10.7 Z; - r 10 19 0.9 3.4 0; - r 13.1 19 0.9 3.4 0
        ghost: p M4 22 V11 A8 8 0 0 1 20 11 V22 L17.3 19.5 L14.7 22 L12 19.5 L9.3 22 L6.7 19.5 Z; - | o 9 11 1.7
        paw: e 12 16.4 5.6 4.8; | o 5 10.6 2.4; | o 9.4 5.9 2.6
        bird: p M1.5 8 C6 5 10 7 12 11.5 C14 7 18 5 22.5 8 C18.5 8.4 16 10.4 14.5 14 C13.7 16.3 13 17.3 12 17.3 S10.3 16.3 9.5 14 C8 10.4 5.5 8.4 1.5 8 Z
        fish: p M1.5 12 C5 6.2 12 5.5 16.5 10.6 L22.5 6.5 V17.5 L16.5 13.4 C12 18.5 5 17.8 1.5 12 Z; - o 6.6 11 1.2
        butterfly: | p M11 12 C9 5 2 2.5 1.5 6.5 C1.2 10 4 12.6 7 13 C3.5 14 3.5 20.5 7 20.5 C9.5 20.5 11 17 11 14 Z; l 12 7.4 12 18.4 1.7
        note: e 6.8 18.2 3.8 3.2; e 17.4 16 3.8 3.2; p M8.5 4.8 L21.2 2 V16 H19 V7.6 L10.6 9.5 V18.2 H8.5 Z
        guitar: o 7.5 16 5.2; o 11.4 12.2 3.7; l 12 11.6 19.6 4 2.2; l 18.6 2.8 21.2 5.4 2.6; - o 8.8 14.8 1.8
        mic: r 8.4 1.5 7.2 13 3.6; w 2 M5 11.5 A7 7 0 0 0 19 11.5; l 12 18.5 12 21.4 2; l 8.4 21.6 15.6 21.6 1.8
        headphones: w 2.2 M3.6 15 V12 A8.4 8.4 0 0 1 20.4 12 V15; | r 2 13.5 5.4 8 2
        speaker: p M1.5 8.5 H6 L12 3.5 V20.5 L6 15.5 H1.5 Z; w 2 M15 8.8 Q17 12 15 15.2 M18.2 5.8 Q22 12 18.2 18.2
        phone: r 6 1.5 12 21 2.4; - r 7.6 4.6 8.8 13.2 0.4; - o 12 20.1 0.9
        message: r 1.5 3 21 14.5 4; p M6 16 V22.5 L12.5 17 Z; - o 7.4 10.2 1.3; - o 12 10.2 1.3; - o 16.6 10.2 1.3
        letter: r 1.5 4.5 21 15 1.8; - w 1.6 M2.5 6.5 L12 13.6 L21.5 6.5
        camera: r 1.5 6.5 21 14 2.4; p M8 6.5 L9.4 3.8 H14.6 L16 6.5 Z; - o 12 13.4 4.6; o 12 13.4 2.6
        film: r 1.5 8.5 21 13 1.4; p M1.5 7.4 L2.4 3.6 L22 1.6 L22.6 5.2 Z; - w 1.4 M7 7.6 L9.4 2 M13.4 7 L15.8 1.6 
        game: r 1.5 6.5 21 12 6; - l 5.6 12.5 10 12.5 1.7; - l 7.8 10.3 7.8 14.7 1.7; - o 15 14 1.2; - o 18 11 1.2
        bulb: o 12 8.8 7.4; r 8.8 13.5 6.4 4.4 0.6; r 8.8 18.8 6.4 1.6 0.6; r 10 21.2 4 1.5 0.6
        candle: r 8 10 8 12.4 0.8; p M12 1.2 C14.4 4 15 5 15 6.4 A3 3 0 0 1 9 6.4 C9 5 9.6 4 12 1.2 Z
        book: p M11.2 5.5 C8.5 3.6 5 3.4 1.5 4 V19.5 C5 18.9 8.5 19.2 11.2 21 Z; p M12.8 5.5 C15.5 3.6 19 3.4 22.5 4 V19.5 C19 18.9 15.5 19.2 12.8 21 Z
        pen: p M3 21.5 L4.4 15.6 L16.6 3.4 L20.9 7.7 L8.7 19.9 Z; - w 1.2 M14.2 5.6 L18.6 10
        clock: o 12 12 10.5; - w 1.9 M12 5.8 V12.4 L16 14.8
        hourglass: p M5 1.5 H19 V4 H18 C18 8.5 14.5 10 14 12 C14.5 14 18 15.5 18 20 H19 V22.5 H5 V20 H6 C6 15.5 9.5 14 10 12 C9.5 10 6 8.5 6 4 H5 Z
        calendar: r 2 4 20 18 2; | l 7.4 2.4 7.4 5.6 2; - r 4 9 16 1.4 0; - r 6 13 3 3 0.4; - r 10.5 13 3 3 0.4; - r 15 13 3 3 0.4
        key: o 7 8 5.6; - o 6.6 7.6 2.3; l 10.6 11.6 20.4 21.4 2.6; l 16.6 17.6 19.4 14.8 2.4
        lock: r 4 10 16 12.4 2; w 2.4 M7.6 11 V7.4 A4.4 4.4 0 0 1 16.4 7.4 V11; - o 12 15 1.8; - r 11.2 15 1.6 4 0.5
        door: r 5 1.5 14 21 0.8; - o 15.8 12.4 1.3
        bed: r 1.5 11.5 21 6 1.2; r 1.5 5 2.2 16.5 0.6; r 20.3 14 2.2 7.5 0.6; r 5 7.4 7.4 4.8 1.6
        money: r 1.5 5.5 21 13 1.6; - o 12 12 3.6; - | o 5 12 1.1; o 12 12 1.8
        gift: r 2 7.5 20 4.4 0.8; r 3.4 13 17.2 9.2 0.8; - r 10.9 7 2.2 16 0; | o 8.7 4.8 2.7; - | o 8.7 4.8 1.1
        bell: p M12 1.8 C17 2.8 18.5 6 18.5 10.5 C18.5 14.5 19.5 16 21 17.5 H3 C4.5 16 5.5 14.5 5.5 10.5 C5.5 6 7 2.8 12 1.8 Z; e 12 20.2 2.6 2
        trophy: p M6.5 2 H17.5 V9 A5.5 5.5 0 0 1 6.5 9 Z; w 1.8 M6.5 4 H2.8 C2.8 8.5 4.5 10 7 10.5 M17.5 4 H21.2 C21.2 8.5 19.5 10 17 10.5; r 11 14 2 5 0; r 7 18.6 10 3.4 0.8
        balloon: e 12 9 7.4 8; p M12 16 L14 19 H10 Z; w 1.3 M12 19 Q9.8 20.8 12 22.8
        ball: o 12 12 10.5; - s 12 12 4.4 3.6 5; - *5 w 1.4 M12 7.6 V2
        """.split(separator: "\n").map { line in
            let cut = line.firstIndex(of: ":")!
            return (line[..<cut].trimmingCharacters(in: .whitespaces), line[line.index(after: cut)...].trimmingCharacters(in: .whitespaces))
        })

    /// Which emojis each icon can stand for.
    private static let byEmoji: [String: String] = {
        var all: [String: String] = [:]
        for line in """
        person 👤 👦 👨 🧔 👩 👧 🧒 👶 👴 👵 🧍 🙋 💁 👰 🫵 👉 🤴 👸 🕵️ 👮 👷 🤠
        people 👥 👫 👭 👬 👪 👩‍👧 👨‍👧 💑 🤗 🫂 👯 🤝
        runner 🏃 🚶 💃 🕺 🩰 🤸 🧗 🏄 ⛷️
        eye 👁️ 👀 🔭 🔍 🔎
        house 🏡 🏠 🏫 🏨
        shirt 👕 👚 👔 🧥 👖 🧣
        dress 👗
        shoe 👟 👞 👢 👠
        hat 🎩 🧢 👒
        glasses 😎 🕶️ 🤓
        crown 👑
        ring 💍 💒
        diamond 💎
        bottle 🍾 🍶
        glass 🍷 🥂 🍸 🍹 🥃 🍻 🍺
        cup ☕ 🍵 🫖
        food 🍽️ 🍲 🍳 😋
        cake 🎂 🍰
        car 🚗 🚙 🏎️ 🚕 🚖 🚓 🚔
        train 🚂 🚆 🚇 🚌
        plane ✈️ 🛫 🛩️
        rocket 🚀
        boat ⛵ 🚢 🛶 ⚓
        suitcase 🧳 💼
        road 🛣️
        building 🏙️ 🌆 🌃 🏢 🏬 🏥 🌇
        tower 🗼
        bridge 🌉
        mountain 🏔️ ⛰️ 🗻 🌋
        tree 🌲 🌳 🌴 🎄 🏞️
        leaf 🌿 🍃 🍂 🍁 🌱 🌾 🍀
        flower 🌸 🌹 🌻 🌼 🌷 🌺 💐 🥀
        sun ☀️ 🌞 🌅 🌄 🌤️ 🥵
        moon 🌙 🌑 🌕 🌛 🌝 🌚 🌘
        star ⭐ 🌟 🌠
        sparkle ✨ 💫 🌌 🪄
        cloud ☁️ ⛅ 🌥️
        rain 🌧️ ⛈️ 🌩️
        umbrella ☔ 🌂
        snow ❄️ ☃️ 🌨️ ⛄ 🥶 🧊
        bolt ⚡ 🔋 🔌
        fire 🔥 ❤️‍🔥
        drop 💧 🩸 🚰
        wave 🌊
        smoke 💨 🌬️ 🌫️ 😮‍💨 🌪️
        globe 🌍 🌎 🌏 🌐
        pin 🗺️ 🧭
        flag 🚩 🏁 🏳️
        heart ❤️ 💗 💓 💖 💕 💞 💘 💝 😍 🥰 💛 💙 💜 💚 🧡 🤎 🖤 🤍 🩶
        heartbreak 💔
        hand ✋ 🤲 👐 🙌 👋 🙏 👏
        footprints 👣 🦶
        lips 💋 👄 😘 😗 😚
        smile 😊 😄 😁 🙂 😆 😌 🥳
        sad 😔 🙁 😞 😟
        tear 😢 😭 🥺
        sleep 😴 💤 🥱
        skull 💀 ☠️ 🦴
        ghost 👻
        paw 🐾 🐶 🐕 🐱 🐈 😺 🐻 🐺 🐯 🐅 🦁 🦊
        bird 🐦 🕊️ 🦅 🦢 🪽
        fish 🐟 🐠
        butterfly 🦋
        note 🎶 🎵 🎼 🎹 🎻 🎷 🎺
        guitar 🎸
        mic 🎤 👩‍🎤 🗣️
        headphones 🎧
        speaker 🔊 📢
        phone 📱 ☎️ 📞
        message 💬 💭
        letter 💌 ✉️ 📩 📬
        camera 📸 📷 🎥 🖼️
        film 🎬 🍿
        game 🎮 🕹️
        bulb 💡 🔦
        candle 🕯️
        book 📖 📚 📜
        pen ✍️ 📝 🖊️ ✏️
        clock ⏰ 🕰️ ⏱️
        hourglass ⏳ ⌛
        calendar 📅 📆 🗓️
        key 🔑 🗝️ 🔓
        lock 🔒 🔐
        door 🚪
        bed 🛏️
        money 💰 💵 💸 🤑
        gift 🎁
        bell 🔔
        trophy 🏆 🥇
        balloon 🎈 🎉 🎊
        ball ⚽ 🏀
        """.split(separator: "\n") {
            let parts = line.split(separator: " ").map(String.init)
            for e in parts.dropFirst() { all[plain(e)] = parts[0] }
        }
        return all
    }()

    static var names: [String] { drawings.keys.sorted() }
    private static func plain(_ emoji: String) -> String { String(String.UnicodeScalarView(emoji.unicodeScalars.filter { $0.value != 0xFE0F })) }

    /// The icon that can stand for an emoji, with its mark, or nil.
    static func stand(for emoji: String) -> String? { byEmoji[plain(emoji)].map { "\(mark)\($0)" } }

    /// Draws an icon into a context whose y runs down, where the icon is 24 by 24.
    static func draw(_ name: String, _ c: CGContext, _ colour: CGColor) {
        guard let text = drawings[name] else { return }
        c.saveGState()
        c.beginTransparencyLayer(auxiliaryInfo: nil)
        c.setFillColor(colour); c.setStrokeColor(colour)
        c.setLineCap(.round); c.setLineJoin(.round)
        for part in text.split(separator: ";") {
            var p = part.trimmingCharacters(in: .whitespaces)
            let cut = p.hasPrefix("-")
            if cut { p = String(p.dropFirst()).trimmingCharacters(in: .whitespaces) }
            c.setBlendMode(cut ? .clear : .normal)
            draw(part: p, c)
        }
        c.endTransparencyLayer()
        c.restoreGState()
    }

    private static func draw(part text: String, _ c: CGContext) {
        let rest = String(text.dropFirst()).trimmingCharacters(in: .whitespaces)
        func numbers(_ s: String) -> [CGFloat] { s.split(separator: " ").compactMap { Double($0).map { CGFloat($0) } } }
        switch text.first {
        case "|":
            draw(part: rest, c)
            c.saveGState(); c.concatenate(CGAffineTransform(a: -1, b: 0, c: 0, d: 1, tx: 24, ty: 0)); draw(part: rest, c); c.restoreGState()
        case "*":
            let n = Int(String(rest.prefix(1)))!, inner = String(rest.dropFirst()).trimmingCharacters(in: .whitespaces)
            for i in 0..<n {
                c.saveGState()
                c.translateBy(x: 12, y: 12); c.rotate(by: 2 * .pi * CGFloat(i) / CGFloat(n)); c.translateBy(x: -12, y: -12)
                draw(part: inner, c)
                c.restoreGState()
            }
        case "p": c.addPath(Outline.parse(rest)); c.fillPath()
        case "w":
            let gap = rest.firstIndex(of: " ")!
            c.setLineWidth(numbers(String(rest[..<gap]))[0]); c.addPath(Outline.parse(String(rest[gap...]))); c.strokePath()
        case "o": let a = numbers(rest); c.fillEllipse(in: CGRect(x: a[0] - a[2], y: a[1] - a[2], width: 2 * a[2], height: 2 * a[2]))
        case "e": let a = numbers(rest); c.fillEllipse(in: CGRect(x: a[0] - a[2], y: a[1] - a[3], width: 2 * a[2], height: 2 * a[3]))
        case "r": let a = numbers(rest); c.addPath(rounded(CGRect(x: a[0], y: a[1], width: a[2], height: a[3]), a[4])); c.fillPath()
        case "l": let a = numbers(rest); c.setLineWidth(a[4]); c.move(to: CGPoint(x: a[0], y: a[1])); c.addLine(to: CGPoint(x: a[2], y: a[3])); c.strokePath()
        case "s":
            let a = numbers(rest), n = Int(a[4])
            for i in 0..<(2 * n) {
                let angle = CGFloat.pi * CGFloat(i) / CGFloat(n), r = i % 2 == 0 ? a[2] : a[3], p = CGPoint(x: a[0] + sin(angle) * r, y: a[1] - cos(angle) * r)
                if i == 0 { c.move(to: p) } else { c.addLine(to: p) }
            }
            c.closePath(); c.setLineWidth(1.2); c.drawPath(using: .fillStroke)
        default: break
        }
    }
}

/// A box with round corners that never asks for more than half its size.
func rounded(_ r: CGRect, _ corner: CGFloat) -> CGPath {
    let k = max(0, min(corner, min(r.width, r.height) / 2 - 0.001))
    return CGPath(roundedRect: r, cornerWidth: k, cornerHeight: k, transform: nil)
}

/// Reads the path language of SVG, as far as the icons use it: M L H V C S Q T A Z in capitals.
enum Outline {
    static func parse(_ text: String) -> CGPath {
        let path = CGMutablePath(), all = Array(text.unicodeScalars)
        var i = 0, at = CGPoint.zero, start = CGPoint.zero, handle = CGPoint.zero, before: Unicode.Scalar = "M", command: Unicode.Scalar = "M"
        func skip() { while i < all.count, all[i] == " " || all[i] == "," { i += 1 } }
        func number() -> CGFloat {
            skip()
            let from = i
            if i < all.count, all[i] == "-" || all[i] == "+" { i += 1 }
            var dot = false
            while i < all.count, ("0"..."9").contains(all[i]) || (all[i] == "." && !dot) { if all[i] == "." { dot = true }; i += 1 }
            var s = String.UnicodeScalarView(); s.append(contentsOf: all[from..<i])
            return CGFloat(Double(String(s)) ?? 0)
        }
        func point() -> CGPoint { let x = number(); return CGPoint(x: x, y: number()) }
        while true {
            skip()
            if i >= all.count { break }
            if ("A"..."Z").contains(all[i]) { command = all[i]; i += 1 } else if command == "M" { command = "L" } else if command == "Z" { break }
            let mirrored = CGPoint(x: 2 * at.x - handle.x, y: 2 * at.y - handle.y)
            switch command {
            case "M": at = point(); start = at; path.move(to: at)
            case "L": at = point(); path.addLine(to: at)
            case "H": at.x = number(); path.addLine(to: at)
            case "V": at.y = number(); path.addLine(to: at)
            case "C": let a = point(); handle = point(); at = point(); path.addCurve(to: at, control1: a, control2: handle)
            case "S": let a = before == "C" || before == "S" ? mirrored : at; handle = point(); at = point(); path.addCurve(to: at, control1: a, control2: handle)
            case "Q": handle = point(); at = point(); path.addQuadCurve(to: at, control: handle)
            case "T": handle = before == "Q" || before == "T" ? mirrored : at; at = point(); path.addQuadCurve(to: at, control: handle)
            case "A":
                let r = point(), turn = number(), large = number() != 0, sweep = number() != 0, to = point()
                arc(path, at, to, r, turn * .pi / 180, large, sweep)
                at = to
            case "Z": path.closeSubpath(); at = start
            default: break
            }
            before = command
        }
        return path
    }

    /// From the two ends of an arc to its middle, as SVG describes it.
    private static func arc(_ path: CGMutablePath, _ from: CGPoint, _ to: CGPoint, _ r: CGPoint, _ turn: CGFloat, _ large: Bool, _ sweep: Bool) {
        if from == to { return }
        var rx = abs(r.x), ry = abs(r.y)
        if rx == 0 || ry == 0 { path.addLine(to: to); return }
        let c = cos(turn), s = sin(turn), dx = (from.x - to.x) / 2, dy = (from.y - to.y) / 2, x = c * dx + s * dy, y = -s * dx + c * dy
        let over = x * x / (rx * rx) + y * y / (ry * ry)
        if over > 1 { rx *= over.squareRoot(); ry *= over.squareRoot() }
        let below = rx * rx * y * y + ry * ry * x * x, k = (large == sweep ? -1 : 1) * max(0, (rx * rx * ry * ry - below) / below).squareRoot()
        let cx = k * rx * y / ry, cy = -k * ry * x / rx
        let a = atan2((y - cy) / ry, (x - cx) / rx), b = atan2((-y - cy) / ry, (-x - cx) / rx)
        var way = b - a
        if sweep, way < 0 { way += 2 * .pi } else if !sweep, way > 0 { way -= 2 * .pi }
        let place = CGAffineTransform(a: c * rx, b: s * rx, c: -s * ry, d: c * ry, tx: c * cx - s * cy + (from.x + to.x) / 2, ty: s * cx + c * cy + (from.y + to.y) / 2)
        path.addRelativeArc(center: .zero, radius: 1, startAngle: a, delta: way, transform: place)
    }
}

/// The picture beside a word: a colour emoji, or a simple solid icon in the colour of the lyrics.
enum IconArt {
    private static let pixels = 200
    private static var drawn: [String: CGImage] = [:]

    static func get(_ icon: String, _ colour: RGB) -> CGImage? {
        let shape = icon.first == IconShapes.mark, key = shape ? icon + colour.hex : icon
        if let done = drawn[key] { return done }
        if drawn.count > 120 { drawn = [:] }
        let made = shape ? draw(String(icon.dropFirst()), colour) : emoji(icon)
        drawn[key] = made
        return made
    }

    private static func draw(_ name: String, _ colour: RGB) -> CGImage? {
        let edge = 1.6, k = Double(pixels) / (24 + 2 * edge)
        guard let c = Canvas.make(pixels, pixels) else { return nil }
        c.scaleBy(x: k, y: k); c.translateBy(x: edge, y: edge)
        // The same soft rim as the letters have
        c.setShadow(offset: .zero, blur: 1.5 * k, color: CGColor(gray: 0, alpha: 0.55))
        IconShapes.draw(name, c, colour.cg)
        return c.makeImage()
    }

    /// Whether this version of macOS knows the emoji: then it is one single glyph.
    static func canShow(_ e: String) -> Bool {
        let line = CTLineCreateWithAttributedString(NSAttributedString(string: e, attributes: [.font: NSFont.systemFont(ofSize: 20)]))
        guard CTLineGetGlyphCount(line) == 1, let run = (CTLineGetGlyphRuns(line) as! [CTRun]).first else { return false }
        var g = CGGlyph()
        CTRunGetGlyphs(run, CFRange(location: 0, length: 1), &g)
        return g != 0
    }

    private static func emoji(_ e: String) -> CGImage? {
        let n = 224, line = CTLineCreateWithAttributedString(NSAttributedString(string: e, attributes: [.font: NSFont.systemFont(ofSize: 160)]))
        guard let c = Canvas.make(n, n, down: false) else { return nil }
        let box = CTLineGetImageBounds(line, c), side = Double(n) * 0.90
        if box.width < 1 || box.height < 1 { return nil }
        let k = side / Double(max(box.width, box.height))
        func plain(_ c: CGContext) {
            c.saveGState()
            c.translateBy(x: CGFloat(n) / 2, y: CGFloat(n) / 2); c.scaleBy(x: k, y: k); c.translateBy(x: -box.midX, y: -box.midY)
            c.textPosition = .zero
            CTLineDraw(line, c)
            c.restoreGState()
        }
        plain(c)
        // Black hearts and grey notes would vanish on a dark screen, so dark emojis get a light rim.
        var light = 0.0, area = 1.0
        if let p = c.data?.assumingMemoryBound(to: UInt8.self) {
            for y in stride(from: 0, to: n, by: 3) { for x in stride(from: 0, to: n, by: 3) {
                let i = y * c.bytesPerRow + x * 4
                light += 0.299 * Double(p[i]) + 0.587 * Double(p[i + 1]) + 0.114 * Double(p[i + 2]); area += Double(p[i + 3]) / 255
            } }
        }
        guard light / area < 95, let picture = c.makeImage(), let r = Canvas.make(n, n, down: false) else { return c.makeImage() }
        let all = CGRect(x: 0, y: 0, width: n, height: n), reach = Double(n) * 0.04
        for i in 0..<16 {
            let a = Double(i) * .pi / 8
            r.saveGState()
            r.translateBy(x: cos(a) * reach, y: sin(a) * reach)
            r.clip(to: all, mask: Canvas.alpha(picture) ?? picture)
            r.setFillColor(CGColor(srgbRed: 0.91, green: 0.91, blue: 0.94, alpha: 1)); r.fill(all)
            r.restoreGState()
        }
        r.draw(picture, in: all)
        return r.makeImage()
    }
}

/// Bitmaps to draw into.
enum Canvas {
    static let space = CGColorSpace(name: CGColorSpace.sRGB)!

    /// `down`: y runs down from the top, as in all of the lyrics scenes.
    static func make(_ w: Int, _ h: Int, down: Bool = true) -> CGContext? {
        guard w > 0, h > 0, let c = CGContext(data: nil, width: w, height: h, bitsPerComponent: 8, bytesPerRow: w * 4, space: space, bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue) else { return nil }
        if down { c.translateBy(x: 0, y: CGFloat(h)); c.scaleBy(x: 1, y: -1) }
        c.interpolationQuality = .high
        return c
    }

    /// Draws an image upright in a context whose y runs down.
    static func put(_ image: CGImage, _ r: CGRect, _ c: CGContext) {
        c.saveGState()
        c.translateBy(x: r.minX, y: r.maxY); c.scaleBy(x: 1, y: -1)
        c.draw(image, in: CGRect(origin: .zero, size: r.size))
        c.restoreGState()
    }

    /// How solid each place of a picture is, for use as a mask.
    static func alpha(_ image: CGImage) -> CGImage? {
        guard let c = CGContext(data: nil, width: image.width, height: image.height, bitsPerComponent: 8, bytesPerRow: image.width, space: CGColorSpaceCreateDeviceGray(), bitmapInfo: CGImageAlphaInfo.none.rawValue),
              let source = image.dataProvider?.data, let from = CFDataGetBytePtr(source), let to = c.data?.assumingMemoryBound(to: UInt8.self) else { return nil }
        for y in 0..<image.height { for x in 0..<image.width { to[y * image.width + x] = from[y * image.bytesPerRow + x * 4 + 3] } }
        return c.makeImage()
    }

    static func image(_ bytes: [UInt8], _ w: Int, _ h: Int) -> CGImage? {
        CGDataProvider(data: Data(bytes) as CFData).flatMap { CGImage(width: w, height: h, bitsPerComponent: 8, bitsPerPixel: 32, bytesPerRow: w * 4, space: space, bitmapInfo: CGBitmapInfo(rawValue: CGImageAlphaInfo.premultipliedLast.rawValue), provider: $0, decode: nil, shouldInterpolate: true, intent: .defaultIntent) }
    }
}
