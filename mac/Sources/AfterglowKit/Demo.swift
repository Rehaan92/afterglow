import AppKit

/// Two made-up songs that show everything without a music app.
public enum Demo {
    public static let length = 48.0
    public static let tracks = [Track(title: "Paper Lanterns", artist: "The Demo Lights", album: "Quiet Harbour"), Track(title: "Glass Tide", artist: "Northbound Demo", album: "Low Water")]
    private static let hues = [(330.0, 25.0), (190.0, 260.0)]

    /// Original demo text, written for this app.
    public static let lyrics = """
    [00:03.00]Afterglow is warming up the room
    [00:07.00]A paper plane goes sailing past the moon
    [00:11.50]Every window hums a different tune
    [00:16.00]And my heart keeps time beneath the neon
    [00:21.00]
    [00:28.00]Hold the light a little longer
    [00:31.50]You and I and all the colours
    [00:35.50]Slowly turning into morning
    [00:40.00]
    """

    public static func art(_ index: Int) -> CGImage {
        let n: CGFloat = 600, (h1, h2) = hues[index], space = CGColorSpace(name: CGColorSpace.sRGB)!
        let c = CGContext(data: nil, width: 600, height: 600, bitsPerComponent: 8, bytesPerRow: 0, space: space, bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue)!
        c.translateBy(x: 0, y: n); c.scaleBy(x: 1, y: -1)
        let sky = CGGradient(colorsSpace: space, colors: [RGB(h: h1, s: 0.75, v: 0.35).cg, RGB(h: h2, s: 0.8, v: 0.95).cg] as CFArray, locations: nil)!
        c.drawLinearGradient(sky, start: .zero, end: CGPoint(x: n * 0.2, y: n), options: [.drawsBeforeStartLocation, .drawsAfterEndLocation])
        for i in stride(from: 6, through: 0, by: -1) {
            c.setFillColor(RGB(h: h2, s: 0.55 - Double(i) * 0.05, v: 1).cg.copy(alpha: i == 0 ? 1 : 0.13)!)
            let r = 95 + CGFloat(i) * 32
            c.fillEllipse(in: CGRect(x: n / 2 - r, y: n * 0.44 - r, width: 2 * r, height: 2 * r))
        }
        for i in 0..<4 {
            let k = CGFloat(i), y = n * (0.62 + k * 0.1)
            c.setFillColor(RGB(h: h1, s: 0.8, v: 0.6 - Double(i) * 0.13).cg.copy(alpha: 0.85)!)
            c.move(to: CGPoint(x: 0, y: n)); c.addLine(to: CGPoint(x: 0, y: y))
            c.addCurve(to: CGPoint(x: n, y: y - 20), control1: CGPoint(x: n * 0.3, y: y - 70 + k * 40), control2: CGPoint(x: n * 0.6, y: y + 80 - k * 30))
            c.addLine(to: CGPoint(x: n, y: n)); c.closePath(); c.fillPath()
        }
        return c.makeImage()!
    }
}
