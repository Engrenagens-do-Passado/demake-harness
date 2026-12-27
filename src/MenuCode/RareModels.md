# Rare Xbox 360 model reader

`RareModels` consumes the matching CPU and GPU slices of one CAFF
`aid_model_` asset. The export command selects versions 4.00 and 4.01.
The graph and GPU offsets in these samples are relative to each slice.
The paired entry records in the source report retain the section offsets.

The parser follows the child and sibling links, checks parent links and
rejects cycles. The observed root is either a direct pointer at 0x14
or follows a count and 52-byte transform records. Node 1 identifies
vertex programs, node 2 provides stream descriptors, and nodes 6 and 7
describe indexed draws. Draws can have a single range or up to eight
split ranges. In a split range the low halfword gives the index count.
The high field is bounded by the triangle count, but its purpose remains
unverified. The output retains all valid triangles in the range.

The position and UV offsets are checked against the first vertex program
associated with the stream. The bit layout comes from Xenia Canary
`f21ebd49e979e44f081f474df78c3fbfee9cb3f2`,
[`VertexFetchInstruction`](https://github.com/xenia-canary/xenia-canary/blob/f21ebd49e979e44f081f474df78c3fbfee9cb3f2/src/xenia/gpu/ucode.h)
and [`VertexFormat`](https://github.com/xenia-canary/xenia-canary/blob/f21ebd49e979e44f081f474df78c3fbfee9cb3f2/src/xenia/gpu/xenos.h).
Only the observed leading float3 position and first declared half2 UV
with the matching swizzle and stride are supported. A zero UV count
leaves the UV channel absent, even when an additional half2 fetch exists.
Auxiliary streams are range checked but omitted. Each exported mesh
contains the source positions and 16-bit triangle indices widened to
32 bits. Meshes are numbered in graph traversal order.

The output is unposed geometry. The reader does not evaluate transforms,
skinning, material bindings, face visibility or level selection. It
does not infer normals from the packed attributes. Triangle winding and
UV orientation are retained in the observed file order and require a
renderer comparison. The reader rejects the entire asset if a required
stream or draw cannot be validated.

Run `MenuCode --test` with the harness launcher and a fresh private
workspace. Synthetic checks cover direct and split indices, absent UVs,
secondary streams, nonfinite coordinates, stride and range errors, and
cyclic or truncated graph nodes. For a private regression sample use
the first game's package 10, bundle index 6, asset 20. The two streams
have strides of 36 and 28 bytes. Together they contain 740 vertices
and 820 triangles. In Trouble in Paradise, package 10, bundle index 4,
asset 3 has 535 vertices and 790 triangles. These counts establish
structural decoding for those samples only.
