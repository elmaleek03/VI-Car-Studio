namespace GTA6TechStudio.Services.World;

/// <summary>
/// The shaders "Render car" shares with the Map Editor of Vice City Studio, which VICS doesn't have: its lines and solid tools, and what makes
/// the picture of the light that was drawn. The names are VCS's, so that its changes can be taken over.
/// </summary>
internal static class WorldShaders
{
    private const string Common = @"
cbuffer Frame : register(b0)
{
    row_major float4x4 view;   // of what is relative to the eye
    float3 eye; float fog;
    float2 pixel; float perPixel; float time;   // two pixels of the screen in its own units; metres a pixel covers one metre away
    row_major float4x4 back;   // from the screen back to what is relative to the eye
    // the light of the time of day (SkyLight.cs), linear
    float3 sun; float night;           // the way to the sun (or the moon); 0 by day, 1 at night
    float3 sunLight; float exposure;
    float3 zenith; float lamps;        // how bright the street lights are
    float3 horizon; float indoors;     // 1: the eye is in a building
    float3 skyFill; float lampCount;   // the light from the sky above, and from the ground below
    float3 groundFill; float turn;     // changes with each picture of a camera at rest
    row_major float4x4 sunAt[4];       // from what is relative to the eye to the sun's maps, the nearest first
    float4 sunTexel;                   // metres a texel of each covers
    float4 sunInfo;                    // x: on; y: a texel in the map's own units; z: how much nearer a surface may be and still lit
    row_major float4x4 skyAt;          // the same for one way of the sky
    float3 skyWay; float skyOn;
    float3 roomFill; float skyTexel;   // the light that comes back from the walls of a room
    row_major float4x4 before;         // from what is relative to the eye to the screen of the picture before this one
    float mirrors; float3 frameSpare;  // 1: that picture is there to be mirrored
};

static const float Pi = 3.14159265;
float Bright(float3 c) { return dot(c, float3(0.2126, 0.7152, 0.0722)); }

// the haze looked through towards d: the horizon's colour, lit up towards the sun
float3 Haze(float3 d)
{
    float2 flat = d.xz / max(length(d.xz), 1e-4);
    float toward = saturate(dot(flat, normalize(sun.xz + 1e-4)));
    return horizon + sunLight * pow(toward, 6) * 0.12 * saturate(1 - abs(sun.y) * 2.5) + sunLight * pow(toward, 24) * 0.05;
}

// the sky without the sun itself
float3 Heaven(float3 d)
{
    float up = saturate(d.y);
    return d.y >= 0 ? lerp(Haze(d), zenith, pow(up, 0.5)) : Haze(d) * (0.8 + 0.2 * saturate(1 + d.y * 5));
}

float3 SkyOf(float3 d)
{
    float3 c = Heaven(d);
    float s = saturate(dot(d, sun));
    c += sunLight * (pow(s, 12) * 0.05 + pow(s, 200) * 0.6) * (1 - night * 0.8);
    // the disc: the sun's half a degree, the moon's a little less bright
    c += sunLight * smoothstep(0.99985, 0.99992, s) * (night > 0.5 ? 1.5 : 40);
    return c;
}

float Clear(float3 rel) { return exp(-pow(length(rel) * fog, 1.3)); }
float3 Misty(float3 colour, float3 rel) { return lerp(Haze(rel / max(length(rel), 1e-4)), colour, Clear(rel)); }

float2 Octahedral(float3 n)
{
    n /= abs(n.x) + abs(n.y) + abs(n.z);
    return n.z >= 0 ? n.xy : (1 - abs(n.yx)) * (n.xy >= 0 ? 1 : -1);
}
float3 FromOctahedral(float2 e)
{
    float3 n = float3(e, 1 - abs(e.x) - abs(e.y));
    float under = saturate(-n.z);
    n.xy += n.xy >= 0 ? -under : under;
    return normalize(n);
}
// a pattern of dots without clumps, for each picture as far on as `step`: many of them fill the way from 0 to 1 evenly
float Dots(float2 at, float step) { return frac(52.9829189 * frac(dot(at, float2(0.06711056, 0.00583715))) + turn * step); }
float Dots(float2 at) { return Dots(at, 0.6180340); }
";

    public const string Source = Common + @"
struct Flat { float4 at : SV_Position; float4 colour : COLOR; float2 across : TEXCOORD; };
float4 FlatP(Flat i) : SV_Target { return i.colour; }

struct Line { float3 from : POSITION0; float width : WIDTH; float3 to : POSITION1; float4 colour : COLOR; uint k : SV_VertexID; };
Flat LineV(Line i)
{
    static const float2 Corners[6] = { float2(0, -1), float2(1, -1), float2(1, 1), float2(0, -1), float2(1, 1), float2(0, 1) };
    float2 q = Corners[i.k];
    float4 a = mul(float4(i.from - eye, 1), view), b = mul(float4(i.to - eye, 1), view);
    const float near = 0.05;
    if (a.w < near && b.w >= near) a = lerp(a, b, (near - a.w) / (b.w - a.w));
    else if (b.w < near && a.w >= near) b = lerp(b, a, (near - b.w) / (a.w - b.w));
    float2 along = (b.xy / b.w - a.xy / a.w) / pixel;
    float l = length(along);
    along = l < 1e-5 ? float2(1, 0) : along / l;
    float4 at = q.x < 0.5 ? a : b;
    if (a.w < near && b.w < near) at = float4(5, 5, 0, 1);
    Flat o;
    at.xy += float2(-along.y, along.x) * q.y * i.width * 0.5 * pixel * at.w;
    o.at = at;
    o.colour = float4(pow(abs(i.colour.rgb), 2.2), i.colour.a);
    o.across = q;
    return o;
}
struct Solid { float3 at : POSITION; float4 colour : COLOR; };
Flat SolidV(Solid i)
{
    Flat o;
    o.at = mul(float4(i.at - eye, 1), view);
    o.colour = float4(pow(abs(i.colour.rgb), 2.2), i.colour.a);
    o.across = 0;
    return o;
}
";

    /// <summary>What becomes of the light that was drawn: corners darkened, the picture of a resting camera gathered, bright light spilling over, and all of it as a screen shows it.</summary>
    public const string Finish = Common + @"
Texture2DMS<float4> light : register(t0);
Texture2DMS<float4> more : register(t1);
Texture2DMS<float> deep : register(t2);
Texture2D<float> away : register(t3);
Texture2D<float4> faced : register(t4);
Texture2D<float> shaded : register(t5);
Texture2D<float4> one : register(t6);
Texture2D<float4> two : register(t7);
Texture2D<float4> spill : register(t8);
Texture2D<float4> over : register(t9);
Texture2D<float> meter : register(t10);
SamplerState edge : register(s2);
cbuffer Step : register(b1) { float2 texel; float amount; float mix_; float4 plain; };

struct Whole { float4 at : SV_Position; float2 uv : TEXCOORD; };
Whole WholeV(uint k : SV_VertexID)
{
    Whole o;
    float2 q = float2((k << 1) & 2, k & 2);
    o.at = float4(q * 2 - 1, 0, 1);
    o.uv = float2(q.x, 1 - q.y);
    return o;
}

// ---------- corners, where less light comes from all around: at half the size ----------
struct Halves { float away : SV_Target0; float4 faced : SV_Target1; };
Halves HalfP(Whole i)
{
    int2 p = int2(i.at.xy) * 2;
    float d = deep.Load(p, 0);
    Halves o;
    o.away = d > 0 ? 0.08 / d : 1e6;
    o.faced = float4(more.Load(p, 0).xy, 0, 0);
    return o;
}
float3 Spot(float2 uv, float z)
{
    // relative to the eye, from how deep it is
    float4 p = mul(float4(uv * float2(2, -2) + float2(-1, 1), 0.08 / z, 1), back);
    return p.xyz / p.w;
}
float CornerP(Whole i) : SV_Target
{
    float z = away.SampleLevel(edge, i.uv, 0);
    if (z > 900) return 1;
    float3 at = Spot(i.uv, z), n = FromOctahedral(faced.SampleLevel(edge, i.uv, 0).xy * 2 - 1);
    float reach = lerp(1.1, 0.7, indoors) + z * 0.012;
    float2 wide = min(reach / (z * perPixel) * texel * 0.5, 0.18);
    float angle = Dots(i.at.xy) * 2 * Pi, sum = 0, first = Dots(i.at.yx + 17, 0.7548777);
    const uint Many = 14;
    [loop] for (uint k = 0; k < Many; k++)
    {
        float far = (k + first) / Many;
        float2 way; sincos(angle + k * 2.39996, way.y, way.x);
        float2 uv = i.uv + way * far * wide;
        float there = away.SampleLevel(edge, uv, 0);
        float3 v = Spot(uv, there) - at;
        float d2 = dot(v, v), up = dot(v, n) - 0.004 * z - 0.01;
        float f = saturate(1 - d2 / (reach * reach));
        sum += f * f * saturate(up / sqrt(d2 + 1e-5));
    }
    return pow(saturate(1 - 2.6 * sum / Many), 1.15);
}
float SoftP(Whole i) : SV_Target
{
    float z = away.SampleLevel(edge, i.uv, 0), sum = 0, all = 0;
    [unroll] for (int k = -3; k <= 3; k++)
    {
        float2 uv = i.uv + k * texel;
        float w = exp(-abs(away.SampleLevel(edge, uv, 0) - z) / (0.02 * z + 0.02)) * exp(-k * k * 0.16);
        sum += w * shaded.SampleLevel(edge, uv, 0);
        all += w;
    }
    return sum / max(all, 1e-4);
}

// ---------- the samples of each pixel into one ----------
float4 JoinP(Whole i) : SV_Target
{
    int2 p = int2(i.at.xy);
    float z = deep.Load(p, 0);
    z = z > 0 ? 0.08 / z : 1e6;
    float dark = 1;
    if (amount > 0)
    {
        float2 at = i.uv / texel - 0.5, f = frac(at), first = (floor(at) + 0.5) * texel;
        float sum = 0, all = 0;
        [unroll] for (uint k = 0; k < 4; k++)
        {
            float2 step_ = float2(k & 1, k >> 1), uv = first + step_ * texel;
            float w = lerp(1 - f.x, f.x, step_.x) * lerp(1 - f.y, f.y, step_.y) * exp(-abs(away.SampleLevel(edge, uv, 0) - z) / (0.03 * z + 0.02)) + 1e-5;
            sum += w * shaded.SampleLevel(edge, uv, 0);
            all += w;
        }
        dark = lerp(1, sum / all, amount);
    }
    float3 c = 0; float weight = 0, there = 0;
    [unroll] for (uint s = 0; s < SAMPLES; s++)
    {
        float3 one_ = light.Load(p, s).rgb;
        float4 m = more.Load(p, s);
        one_ *= lerp(1, dark, m.z);
        // by how bright it will look: a glint beside a dark edge would leave steps
        float w = 1 / (1 + Bright(one_) * exposure);
        c += one_ * w; weight += w; there += m.w;
    }
    return float4(c / weight, there / SAMPLES);
}

// ---------- a moving view kept steady: most of each picture is the one before, as it is seen from here ----------
float4 Evened(float4 c) { return float4(c.rgb / (1 + Bright(c.rgb) * exposure), c.a); }
float4 SteadyP(Whole i) : SV_Target
{
    int2 p = int2(i.at.xy);
    float4 now = one.Load(int3(p, 0));
    // of what is in front: an edge moves with it
    float d = 0;
    [unroll] for (int k = 0; k < 5; k++) d = max(d, deep.Load(p + int2(k == 1 ? 1 : k == 2 ? -1 : 0, k == 3 ? 1 : k == 4 ? -1 : 0), 0));
    if (d <= 0) return now;
    float4 was = mul(float4(Spot(i.uv, 0.08 / d), 1), before);
    if (was.w <= 0) return now;
    float2 uv = was.xy / was.w * float2(0.5, -0.5) + 0.5;
    if (any(uv < 0) || any(uv > 1)) return now;
    float3 c = Evened(now).rgb, sum = 0, square = 0, lo = 1e6, hi = 0;
    [unroll] for (int y = -1; y <= 1; y++)
        [unroll] for (int x = -1; x <= 1; x++)
        {
            float3 n = Evened(one.Load(int3(clamp(p + int2(x, y), 0, int2(1 / texel) - 1), 0))).rgb;
            sum += n; square += n * n; lo = min(lo, n); hi = max(hi, n);
        }
    // what isn't like anything around here now has gone, and would leave a trail
    float3 mean = sum / 9, wide = sqrt(max(square / 9 - mean * mean, 0)) * 1.5;
    float3 had = clamp(Evened(two.SampleLevel(edge, uv, 0)).rgb, max(lo, mean - wide), min(hi, mean + wide));
    c = lerp(had, c, amount);
    return float4(c / max(1 - Bright(c) * exposure, 1e-3), now.a);
}

float4 CopyP(Whole i) : SV_Target { return one.SampleLevel(edge, i.uv, 0); }

// ---------- bright light spills over ----------
float4 DownP(Whole i) : SV_Target
{
    float3 c = one.SampleLevel(edge, i.uv, 0).rgb * 0.25;
    [unroll] for (uint k = 0; k < 4; k++) c += one.SampleLevel(edge, i.uv + (float2(k & 1, k >> 1) * 2 - 1) * texel, 0).rgb * 0.1875;
    // a single pixel as bright as the sun would flicker
    if (amount > 0) c = lerp(two.SampleLevel(edge, i.uv, 0).rgb, one.SampleLevel(edge, i.uv, 0).rgb, mix_);
    return float4(min(c, 200), 1);
}
float4 UpP(Whole i) : SV_Target
{
    float3 c = 0;
    [unroll] for (int y = -1; y <= 1; y++)
        [unroll] for (int x = -1; x <= 1; x++)
            c += one.SampleLevel(edge, i.uv + float2(x, y) * texel, 0).rgb * (2 - abs(x)) * (2 - abs(y)) / 16;
    return float4(c, 1);
}

// ---------- how bright a room is: the eye gets used to it ----------
float MeterP(Whole i) : SV_Target
{
    float sum = 0;
    [unroll] for (uint k = 0; k < 64; k++) sum += log(max(Bright(one.SampleLevel(edge, (float2(k % 8, k / 8) + 0.5) / 8, 0).rgb), 1e-4));
    float want = indoors > 0 ? clamp(0.75 * pow(0.17 / exp(sum / 64), 0.75), 0.4, 9) : exposure;
    float had = meter.Load(int3(0, 0, 0));
    return had > 0 && amount < 1 ? had * pow(want / had, amount) : want;
}

// ---------- as a screen shows it: AgX (T. Sobotka), as Blender does, by the fit of B. Wrensch ----------
float3 Film(float3 c)
{
    c = mul(float3x3(0.842479062253094, 0.0784335999999992, 0.0792237451477643, 0.0423282422610123, 0.878468636469772, 0.0791661274605434, 0.0423756549057051, 0.0784336, 0.879142973793104), max(c, 0));
    c = saturate((log2(max(c, 1e-10)) + 12.47393) / (12.47393 + 4.026069));
    float3 c2 = c * c, c4 = c2 * c2;
    c = 15.5 * c4 * c2 - 40.14 * c4 * c + 31.96 * c4 - 6.868 * c2 * c + 0.4298 * c2 + 0.1191 * c - 0.00232;
    // a little more contrast and colour than plain: the look Blender calls medium high contrast
    c = pow(max(c, 0), 1.42);
    float grey = Bright(c);
    c = max(grey + (c - grey) * 1.4, 0);
    c = mul(float3x3(1.19687900512017, -0.0980208811401368, -0.0990297440797205, -0.0528968517574562, 1.15190312990417, -0.0989611768448433, -0.0529716355144438, -0.0980434501171241, 1.15107367264116), c);
    return saturate(c);
}
float3 Screen(float3 c) { return c <= 0.0031308 ? c * 12.92 : 1.055 * pow(abs(c), 1 / 2.4) - 0.055; }
float4 ShowP(Whole i) : SV_Target
{
    float4 c = lerp(one.SampleLevel(edge, i.uv, 0), two.SampleLevel(edge, i.uv, 0), mix_);
    if (amount > 0) c.rgb = lerp(c.rgb, spill.SampleLevel(edge, i.uv, 0).rgb, amount);
    float used = meter.Load(int3(0, 0, 0));
    float3 seen = Film(c.rgb * (used > 0 ? used : exposure) * 1.45);
    seen = lerp(plain.rgb, seen, plain.a > 0 ? saturate(c.a) : 1);
    float4 tools = over.SampleLevel(edge, i.uv, 0);
    // the tools' colours were laid over each other as much as they cover
    if (tools.a > 0) seen = lerp(seen, Screen(saturate(tools.rgb / tools.a)), tools.a);
    // so that the sky has no steps
    return float4(seen + (Dots(i.at.xy) - 0.5) / 255, 1);
}
";
}
