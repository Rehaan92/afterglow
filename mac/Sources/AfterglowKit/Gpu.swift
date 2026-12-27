import AppKit
import Metal
import QuartzCore

typealias Four = SIMD4<Float>
extension SIMD4 where Scalar == Float {
    init(_ a: Double, _ b: Double = 0, _ c: Double = 0, _ d: Double = 0) { self.init(Float(a), Float(b), Float(c), Float(d)) }
    init(_ c: RGB, _ d: Double) { self.init(c.r, c.g, c.b, d) }
    init(_ v: SIMD3<Double>, _ d: Double = 0) { self.init(v.x, v.y, v.z, d) }
}

/// The graphics chip, with everything that is drawn on it in this app.
final class Gpu {
    static let shared = Gpu()
    let device: MTLDevice, queue: MTLCommandQueue
    private let library: MTLLibrary
    private var made: [String: MTLRenderPipelineState] = [:]
    let black: MTLTexture
    let near: MTLDepthStencilState, any: MTLDepthStencilState

    private init?() {
        guard let d = MTLCreateSystemDefaultDevice(), let q = d.makeCommandQueue() else { NSLog("Afterglow: no graphics chip for Metal"); return nil }
        do { library = try d.makeLibrary(source: Shaders.source, options: nil) } catch { NSLog("Afterglow: %@", "\(error)"); print("Metal: \(error)"); return nil }
        device = d; queue = q
        func depth(_ on: Bool) -> MTLDepthStencilState? {
            let s = MTLDepthStencilDescriptor()
            s.depthCompareFunction = on ? .lessEqual : .always; s.isDepthWriteEnabled = on
            return d.makeDepthStencilState(descriptor: s)
        }
        let t = MTLTextureDescriptor.texture2DDescriptor(pixelFormat: .rgba8Unorm, width: 1, height: 1, mipmapped: false)
        guard let n = depth(true), let a = depth(false), let b = d.makeTexture(descriptor: t) else { return nil }
        near = n; any = a; black = b
        b.replace(region: MTLRegionMake2D(0, 0, 1, 1), mipmapLevel: 0, withBytes: [0, 0, 0, 255] as [UInt8], bytesPerRow: 4)
    }

    /// `depth`: for a picture in which some things are in front of others.
    func pipeline(_ vertex: String, _ fragment: String, _ format: MTLPixelFormat, depth: Bool = false) -> MTLRenderPipelineState? {
        let key = "\(vertex) \(fragment) \(format.rawValue) \(depth)"
        if let p = made[key] { return p }
        let d = MTLRenderPipelineDescriptor()
        d.vertexFunction = library.makeFunction(name: vertex); d.fragmentFunction = library.makeFunction(name: fragment)
        let c = d.colorAttachments[0]!
        c.pixelFormat = format; c.isBlendingEnabled = true
        c.sourceRGBBlendFactor = .one; c.sourceAlphaBlendFactor = .one
        c.destinationRGBBlendFactor = .oneMinusSourceAlpha; c.destinationAlphaBlendFactor = .oneMinusSourceAlpha
        if depth { d.depthAttachmentPixelFormat = .depth32Float }
        do { let p = try device.makeRenderPipelineState(descriptor: d); made[key] = p; return p } catch { NSLog("Afterglow: %@", "\(error)"); print("Metal: \(key): \(error)"); return nil }
    }

    /// Copies a picture to the graphics chip, with smaller copies of it for when it is shown small.
    func texture(_ image: CGImage, width: Int? = nil, height: Int? = nil, small: Bool = true) -> MTLTexture? {
        let w = min(8192, width ?? image.width), h = min(8192, height ?? max(1, image.height * w / image.width))
        guard let c = Canvas.make(w, h, down: false) else { return nil }
        c.draw(image, in: CGRect(x: 0, y: 0, width: w, height: h))
        guard let bytes = c.data else { return nil }
        let d = MTLTextureDescriptor.texture2DDescriptor(pixelFormat: .rgba8Unorm, width: w, height: h, mipmapped: small && w > 1 && h > 1)
        guard let t = device.makeTexture(descriptor: d) else { return nil }
        t.replace(region: MTLRegionMake2D(0, 0, w, h), mipmapLevel: 0, withBytes: bytes, bytesPerRow: c.bytesPerRow)
        if t.mipmapLevelCount > 1, let b = queue.makeCommandBuffer(), let e = b.makeBlitCommandEncoder() { e.generateMipmaps(for: t); e.endEncoding(); b.commit() }
        return t
    }

    func target(_ w: Int, _ h: Int, _ format: MTLPixelFormat = .bgra8Unorm) -> MTLTexture? {
        let d = MTLTextureDescriptor.texture2DDescriptor(pixelFormat: format, width: max(1, w), height: max(1, h), mipmapped: false)
        d.usage = [.renderTarget, .shaderRead]; d.storageMode = .private
        return device.makeTexture(descriptor: d)
    }

    func pass(_ buffer: MTLCommandBuffer, _ to: MTLTexture, clear: Bool = true, depth: MTLTexture? = nil) -> Brush? {
        let d = MTLRenderPassDescriptor()
        d.colorAttachments[0].texture = to
        d.colorAttachments[0].loadAction = clear ? .clear : .load
        d.colorAttachments[0].clearColor = MTLClearColor(red: 0, green: 0, blue: 0, alpha: 0)
        d.colorAttachments[0].storeAction = .store
        if let depth { d.depthAttachment.texture = depth; d.depthAttachment.loadAction = .clear; d.depthAttachment.clearDepth = 1; d.depthAttachment.storeAction = .dontCare }
        return buffer.makeRenderCommandEncoder(descriptor: d).map { Brush(self, $0, to.pixelFormat, depth != nil) }
    }

    /// Reads a finished picture back.
    func image(_ t: MTLTexture) -> CGImage? {
        let row = (t.width * 4 + 255) / 256 * 256
        guard let to = device.makeBuffer(length: row * t.height, options: .storageModeShared), let b = queue.makeCommandBuffer(), let e = b.makeBlitCommandEncoder() else { return nil }
        e.copy(from: t, sourceSlice: 0, sourceLevel: 0, sourceOrigin: MTLOrigin(), sourceSize: MTLSize(width: t.width, height: t.height, depth: 1), to: to, destinationOffset: 0, destinationBytesPerRow: row, destinationBytesPerImage: row * t.height)
        e.endEncoding(); b.commit(); b.waitUntilCompleted()
        return CGDataProvider(data: Data(bytes: to.contents(), count: row * t.height) as CFData).flatMap {
            CGImage(width: t.width, height: t.height, bitsPerComponent: 8, bitsPerPixel: 32, bytesPerRow: row, space: Canvas.space, bitmapInfo: CGBitmapInfo(rawValue: CGImageAlphaInfo.premultipliedFirst.rawValue | CGBitmapInfo.byteOrder32Little.rawValue), provider: $0, decode: nil, shouldInterpolate: true, intent: .defaultIntent)
        }
    }

    /// A layer that the graphics chip draws into.
    func layer(solid: Bool) -> CAMetalLayer {
        let l = CAMetalLayer()
        l.device = device; l.pixelFormat = .bgra8Unorm; l.framebufferOnly = true; l.isOpaque = solid; l.colorspace = Canvas.space
        return l
    }
}

/// Draws shapes into one picture.
final class Brush {
    private let gpu: Gpu, encoder: MTLRenderCommandEncoder, format: MTLPixelFormat, depth: Bool
    init(_ gpu: Gpu, _ encoder: MTLRenderCommandEncoder, _ format: MTLPixelFormat, _ depth: Bool) { self.gpu = gpu; self.encoder = encoder; self.format = format; self.depth = depth }

    private func start(_ vertex: String, _ fragment: String, _ values: [Four], _ textures: [MTLTexture?], front: Bool) -> Bool {
        guard let p = gpu.pipeline(vertex, fragment, format, depth: depth) else { return false }
        encoder.setRenderPipelineState(p)
        if depth { encoder.setDepthStencilState(front ? gpu.near : gpu.any) }
        encoder.setFragmentBytes(values.isEmpty ? [Four()] : values, length: max(1, values.count) * 16, index: 0)
        for (i, t) in textures.enumerated() { encoder.setFragmentTexture(t ?? gpu.black, index: i) }
        return true
    }

    /// One rectangle around a middle. `front`: things that are behind others stay hidden.
    func rect(_ fragment: String, _ size: CGSize, _ middle: CGPoint?, _ half: CGSize?, _ values: [Four], _ textures: [MTLTexture?] = [], front: Bool = false) {
        guard start("sheet", fragment, values, textures, front: front) else { return }
        let m = middle ?? CGPoint(x: size.width / 2, y: size.height / 2), k = half ?? CGSize(width: size.width / 2, height: size.height / 2)
        encoder.setVertexBytes([Four(size.width, size.height), Four(m.x, m.y, k.width, k.height)], length: 32, index: 0)
        encoder.drawPrimitives(type: .triangleStrip, vertexStart: 0, vertexCount: 4)
    }

    /// The whole picture.
    func rect(_ fragment: String, _ size: CGSize, _ values: [Four], _ textures: [MTLTexture?] = [], front: Bool = false) { rect(fragment, size, nil, nil, values, textures, front: front) }

    /// The same shape many times.
    func many(_ vertex: String, _ fragment: String, _ box: [Four], _ each: [Four], corners: Int, _ values: [Four]) {
        guard !each.isEmpty, start(vertex, fragment, values, [], front: false), let b = gpu.device.makeBuffer(bytes: each, length: each.count * 16, options: .storageModeShared) else { return }
        encoder.setVertexBytes(box, length: box.count * 16, index: 0)
        encoder.setVertexBuffer(b, offset: 0, index: 1)
        encoder.drawPrimitives(type: .triangleStrip, vertexStart: 0, vertexCount: corners, instanceCount: each.count)
    }

    /// A picture on a bent net of points.
    func net(_ points: [Four], _ corners: MTLBuffer, _ count: Int, _ texture: MTLTexture, _ alpha: Double) {
        guard start("bent", "word", [Four(alpha)], [texture], front: false), let b = gpu.device.makeBuffer(bytes: points, length: points.count * 16, options: .storageModeShared) else { return }
        encoder.setVertexBuffer(b, offset: 0, index: 1)
        encoder.drawIndexedPrimitives(type: .triangle, indexCount: count, indexType: .uint16, indexBuffer: corners, indexBufferOffset: 0)
    }

    func end() { encoder.endEncoding() }
}
