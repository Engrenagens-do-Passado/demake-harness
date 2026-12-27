# Rare Xbox 360 textures

The input to `RareTexture` is one dbTexture resource. Pair its CAFF
`.data` and `.gpu` slices by the same asset ID. Passing a whole section
or mixing assets can produce incorrect pixels. `RareFrameCount` reads
the direct 2D header. Pass the **whole matching GPU slice** and a
zero-based frame index to the decoder. The returned RGBA8 buffer has
exactly four bytes per visible texel in row order. Its size excludes
tile padding and lower mip levels.

The field reference was [CAFFeinated, PinataTex.cpp](https://github.com/OlieGamerTV/CAFFeinated/blob/3f10d07a0e29e82c70999809137f1dddc6b62870/code/PinataTex.cpp)
and [PinataTex.h](https://github.com/OlieGamerTV/CAFFeinated/blob/3f10d07a0e29e82c70999809137f1dddc6b62870/code/PinataTex.h)
(MIT). In the local Xbox 360 samples the big-endian 28-byte record has
a table at offset 28 with 52 bytes per frame. The image starts at the
beginning of the GPU slice. The declared stride times the frame count
must match its size. Unsupported layouts raise InvalidDataException.

Xenos tiling follows the block address bit layout documented by Xenia
Canary at revision `f21ebd49e979e44f081f474df78c3fbfee9cb3f2`, in
`src/xenia/gpu/texture_address.h` (Tiled2D). Direct tiled surfaces use
32-block aligned pitch. Linear ARGB rows use 256-byte alignment.
DXT1, DXT3, DXT5 and DXN blocks use byte swaps within 16-bit words.
The shared `Unreal3/TexturePixels.cs` decodes the resulting blocks. DXN
uses unsigned BC5, preserving the two channels without reconstructing
normal vectors. The other supported formats are tiled and linear
A8R8G8B8/X8R8G8B8 and tiled L8. X channels become opaque. The tests
exercise block placement, byte order, multiple frames, invalid input
and alpha decoding under MenuCode's test driver.

The reader rejects cubemaps, arrays, unknown formats, dimensions beyond
4096 pixels per side and ambiguous packed mip tails when a dimension is
16 pixels or smaller and the mip count differs from one. It does not
reconstruct playback timing, shader swizzles, material bindings, gamma
correction, or the original GPU's precise interpolation. A successful
decode establishes layout and byte-count checks only. Verify appearance
separately in a renderer.
