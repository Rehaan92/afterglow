using System.IO;
using System.Runtime.InteropServices;

/// <summary>Compiles a pixel shader with the compiler that is part of Windows.</summary>
static class ShaderMaker
{
    [DllImport("d3dcompiler_47.dll")] static extern int D3DCompile(byte[] source, nint size, [MarshalAs(UnmanagedType.LPStr)] string? name, nint defines, nint include, [MarshalAs(UnmanagedType.LPStr)] string entry, [MarshalAs(UnmanagedType.LPStr)] string target, uint flags, uint flags2, out ID3DBlob? code, out ID3DBlob? errors);
    [ComImport, Guid("8BA5FB08-5195-40e2-AC58-0D989C3A0102"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface ID3DBlob { [PreserveSig] nint GetBufferPointer(); [PreserveSig] nint GetBufferSize(); }

    static byte[] Bytes(ID3DBlob b) { var d = new byte[b.GetBufferSize()]; Marshal.Copy(b.GetBufferPointer(), d, 0, d.Length); return d; }

    public static void Run(string from, string to)
    {
        var source = File.ReadAllBytes(from);
        int result = D3DCompile(source, source.Length, Path.GetFileName(from), 0, 0, "main", "ps_2_0", 1 << 15, 0, out var code, out var errors);
        if (errors is not null) Console.WriteLine(System.Text.Encoding.ASCII.GetString(Bytes(errors)));
        if (result < 0 || code is null) throw new InvalidOperationException($"0x{result:X8}");
        File.WriteAllBytes(to, Bytes(code));
        Console.WriteLine($"{to}: {new FileInfo(to).Length} bytes");
    }
}
