#ifndef GUIDJY_PALETTE_LOOKUP_INCLUDED
#define GUIDJY_PALETTE_LOOKUP_INCLUDED

// Palette swap for indexed sprites.
// _IndexTex: R8 texture, same size as the sprite texture, red = palette index / 255 (Tools/make_index_textures.py).
// _PaletteTex: 256x1 RGBA, one texel per index; index 0 has alpha 0.
// Indices can't be filtered, so filtering is done by hand: the four nearest texels are looked up
// in the palette and blended bilinearly (premultiplied, so transparent texels don't darken edges).
// That matches the bilinear filtering the plain RGBA sprites had.

Texture2D _IndexTex;
Texture2D _PaletteTex;

float4 PaletteTexel(int2 p, int2 size)
{
    p = clamp(p, int2(0, 0), size - 1);
    int index = (int)round(_IndexTex.Load(int3(p, 0)).r * 255.0);
    float4 c = _PaletteTex.Load(int3(index, 0, 0));
    c.rgb *= c.a;
    return c;
}

// uv: sprite texture coordinates; texelSize: the sprite texture's _TexelSize (1/w, 1/h, w, h).
float4 SamplePalette(float2 uv, float4 texelSize)
{
    int2 size = int2(texelSize.zw);
    float2 pos = uv * texelSize.zw - 0.5;
    float2 f = frac(pos);
    int2 p = int2(floor(pos));
    float4 c00 = PaletteTexel(p, size);
    float4 c10 = PaletteTexel(p + int2(1, 0), size);
    float4 c01 = PaletteTexel(p + int2(0, 1), size);
    float4 c11 = PaletteTexel(p + int2(1, 1), size);
    float4 c = lerp(lerp(c00, c10, f.x), lerp(c01, c11, f.x), f.y);
    c.rgb = c.a > 1e-4 ? c.rgb / c.a : 0;
    return c;
}

#endif
