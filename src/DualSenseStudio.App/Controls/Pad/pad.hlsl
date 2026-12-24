// The controller of the 3D view. Compiled ahead of time by scripts/build-pad-shaders.py into Assets/pad.shaders.
#pragma pack_matrix(row_major)

cbuffer Frame : register(b0)
{
    float4x4 ViewProj;      // world to screen
    float4x4 Turned;        // the controller's own space to the world
    float4x4 ToLight;       // world to the key light's shadow map
    float4 Eye;             // w: 1 on a light theme
    float4 Bar;             // light bar, linear; w: strength
    float4 Area;            // where the textures lie: x0, z0, 1/width, 1/depth
    float4 Look;            // lamps in use, seconds, mute light, details (0 in the small gauge)
    float4 Hum[2];          // left and right actuator: strength, phase, x, z
    float4 Right, Up, Back; // the camera's axes, for the studio lights that stand still around it
    float4 Toward;          // where the key light is
    float4 BoxAt[4], BoxAcross[4], BoxHigh[4]; // soft boxes; w: half width, half height
    float4 LampAt[20];      // the controller's own space; w: reach
    float4 LampColor[20];   // the last one is the home key's own light, not a lamp
};
cbuffer Part : register(b1)
{
    float4x4 Placed;        // part to controller
    float4 What;            // kind, symbol, glow, open sky
    float4 Glow;            // colour of its glow
};
Texture2D<float4> Edges : register(t0);     // distances: plates, inner grips, keys, light strips
Texture2D<float4> Marks : register(t1);     // distances: symbols, holes, lettering on the back; open sky
Texture2D<float> Shadow : register(t2);
SamplerState Smooth : register(s0);
SamplerComparisonState Compare : register(s1);

static const float Pi = 3.14159265;

struct Corner { float3 At : POSITION; float4 Normal : NORMAL; };
struct Seen
{
    float4 Screen : SV_Position;
    // Taken inside the triangle: at the outline the middle of a pixel can lie beside it.
    centroid float3 World : TEXCOORD0;
    centroid float3 Own : TEXCOORD1;     // in the controller's space
    centroid float3 Local : TEXCOORD2;   // in the part's space
    centroid float3 Normal : TEXCOORD3;  // in the controller's space
    centroid float Sky : TEXCOORD4;
};

Seen Vertex(Corner c)
{
    Seen s;
    float4 own = mul(float4(c.At, 1), Placed);
    float4 world = mul(own, Turned);
    s.Screen = mul(world, ViewProj);
    s.World = world.xyz; s.Own = own.xyz; s.Local = c.At;
    s.Normal = mul(float4(c.Normal.xyz, 0), Placed).xyz;
    s.Sky = c.Normal.w * What.w;
    return s;
}

float4 Caster(Corner c) : SV_Position
{
    return mul(mul(mul(float4(c.At, 1), Placed), Turned), ToLight);
}

// ---- The studio: soft boxes around the camera, as bright as a reflection of this roughness sees them.
float Box(float3 r, int i, float soft)
{
    float along = dot(r, BoxAt[i].xyz);
    float2 size = float2(BoxAcross[i].w, BoxHigh[i].w);
    float2 q = abs(float2(dot(r, BoxAcross[i].xyz), dot(r, BoxHigh[i].xyz)) / max(along, .05)) - size;
    float2 e = 1 - smoothstep(-soft, soft, q);
    // A wide blur spreads the same light over more of the sky.
    return along > 0 ? e.x * e.y * (size.x * size.y) / ((size.x + soft * .45) * (size.y + soft * .45)) : 0;
}

static const float3 KeyColor = float3(1.0, .965, .92), CoolColor = float3(.55, .72, 1.0), VioletColor = float3(.62, .45, 1.0);

float3 Studio(float3 r, float rough)
{
    float soft = .03 + rough * 1.15;
    float up = dot(r, Up.xyz), back = dot(r, Back.xyz);
    float3 light = lerp(float3(.018, .022, .038), float3(.20, .235, .31), smoothstep(-.9, 1, up + back * .35));
    light += KeyColor * (6.2 * Box(r, 0, soft) + 1.5 * Box(r, 1, soft));
    light += CoolColor * 4.2 * Box(r, 2, soft) + VioletColor * 2.4 * Box(r, 3, soft);
    // The bar's own colour comes back from the floor.
    light += Bar.rgb * .20 * smoothstep(.1, -1, up);
    return light;
}

float3 Around(float3 n)
{
    float up = dot(n, Up.xyz) * .5 + .5, back = dot(n, Back.xyz), right = dot(n, Right.xyz);
    float3 light = lerp(float3(.055, .060, .095), float3(.36, .39, .46), up);
    light += .13 * saturate(back * .7 + .3);
    light += CoolColor * .24 * pow(saturate(right * .8 + .2), 2);
    light += VioletColor * .17 * pow(saturate(-right * .8 + .1), 2);
    light += Bar.rgb * .05 * (1 - up);
    return light * .72;
}

static const float2 Disc[10] = { float2(-.94, -.40), float2(.95, -.27), float2(-.09, -.93), float2(.34, .29), float2(-.82, .46), float2(-.38, .08),
    float2(.67, .76), float2(.54, -.67), float2(-.24, .94), float2(.12, -.34) };

float Lit(float3 world, float3 n, float2 pixel)
{
    float4 at = mul(float4(world + n * .022, 1), ToLight);
    float2 uv = at.xy * float2(.5, -.5) + .5;
    float turn = frac(52.98 * frac(dot(pixel, float2(.0671, .00584)))) * 2 * Pi, s, c;
    sincos(turn, s, c);
    float lit = 0;
    [loop] for (int i = 0; i < 10; i++)
        lit += Shadow.SampleCmpLevelZero(Compare, uv + mul(Disc[i], float2x2(c, -s, s, c)) * .0095, at.z - .0022);
    return lit / 10;
}

float3 Reflected(float3 f0, float rough, float facing)
{
    // Split-sum, fitted (Karis).
    float4 r = rough * float4(-1, -.0275, -.572, .022) + float4(1, .0425, 1.04, -.04);
    float a = min(r.x * r.x, exp2(-9.28 * facing)) * r.x + r.y;
    float2 ab = float2(-1.04, 1.04) * a + r.zw;
    return f0 * ab.x + ab.y;
}

float Middle(float x, float z)
{
    // The same curve as in scripts/build-pad-model.py.
    float s = clamp((z + .1) / 1.65, 0, 1.2);
    return -.60 * s * s * (3 - s) / 2 * (.35 + .65 * smoothstep(.5, 1.3, abs(x))) - .055 * x * x / 4
        - .10 * clamp(-z - .35, 0, 1) * sqrt(clamp(-z - .35, 0, 1));
}

float Hash(float2 p) { return frac(sin(dot(p, float2(127.1, 311.7))) * 43758.5453); }

// ---- Symbols, as distances in the key's own plane; x right, y towards the player.
float Segment(float2 p, float2 a, float2 b) { float2 d = b - a; return length(p - a - d * saturate(dot(p - a, d) / dot(d, d))); }
float Symbol(float2 p, float which)
{
    if (which < 1.5) return abs(length(p) - .073);                                                                    // circle
    if (which < 2.5) return min(Segment(p, float2(-.062, -.062), float2(.062, .062)), Segment(p, float2(-.062, .062), float2(.062, -.062)));
    if (which < 3.5) { float2 q = abs(p) - .062; return abs(max(q.x, q.y)); }                                         // square
    if (which < 4.5) return min(Segment(p, float2(0, -.082), float2(.076, .048)), min(Segment(p, float2(.076, .048), float2(-.076, .048)), Segment(p, float2(-.076, .048), float2(0, -.082))));
    float2 a = float2(abs(p.x), p.y + .29);                                                                           // arrow head
    float d = max(a.y - .026, dot(a - float2(0, -.026), normalize(float2(.052, -.034))));
    return d;
}

// How much one pixel covers, taken once before anything branches: with derivatives inside, every branch would run.
static float PixelOwn, PixelLocal, Mip;

struct Surface { float3 Color; float Rough; float3 F0; float Coat; float3 N; float Sky; float3 Light; float Clear; };

void Bend(inout float3 n, float2 toward, float much) { n = normalize(n + float3(toward.x, 0, toward.y) * much); }
float2 Slope(Texture2D<float4> t, float2 uv, float4 pick)
{
    const float2 e = float2(1.2 / 1024, 1.2 / 704);
    return normalize(float2(dot(t.SampleLevel(Smooth, uv + float2(e.x, 0), Mip) - t.SampleLevel(Smooth, uv - float2(e.x, 0), Mip), pick),
        dot(t.SampleLevel(Smooth, uv + float2(0, e.y), Mip) - t.SampleLevel(Smooth, uv - float2(0, e.y), Mip), pick)) + 1e-6);
}

Surface Shell(Seen s, float3 n)
{
    Surface o = (Surface)0;
    float2 uv = (s.Own.xz - Area.xy) * Area.zw;
    float4 e = Edges.SampleLevel(Smooth, uv, Mip) * .32 - .16, m = Marks.SampleLevel(Smooth, uv, Mip);
    float3 mark = m.rgb * .32 - .16;
    float px = max(PixelOwn * .75, 1e-4);
    float t = s.Own.y - Middle(s.Own.x, s.Own.z);
    // Below this line the back shell begins: lower in the middle, where the dark part wraps round the chin.
    float belt = -.27 * (1 - smoothstep(.70, 1.22, abs(s.Own.x)));
    float front = smoothstep(-px, px, t - belt);
    float plate = smoothstep(-px, px, e.x) * front, inner = smoothstep(-px, px, e.y) * front;
    float white = saturate(max(plate, inner) + 1 - front);
    // It ends where the shell turns down to the far edge: the map is seen from above, and would tear there.
    float strip = smoothstep(-px, px, e.w) * front * smoothstep(.50, .80, n.y);

    float grain = Look.w * (Hash(floor(s.Own.xz * 260) + floor(s.Own.y * 260)) - .5);
    float3 porcelain = float3(.735, .755, .795), coal = float3(.0205, .0215, .0250);
    o.Color = lerp(coal, porcelain * (plate > .5 ? 1 : .93), white);
    o.Rough = lerp(.36, .37, white) + grain * .05;
    o.F0 = .042;
    o.Sky = lerp(lerp(s.Sky, 1, front) * .96, m.a, saturate(n.y * 3) * front);

    // Seams: a dark gap, and beside it an edge that catches the light.
    float seam = abs(e.x) * step(-.02, t - belt) + 9 * step(t, belt - .02), seamIn = abs(e.y) + 9 * step(t, belt);
    float around = abs(t - belt) * (1 + 9 * smoothstep(1.0, .8, abs(s.Own.x)) * 0);
    float gap = 1 - smoothstep(.0035, .0035 + max(.0045, px * 1.5), min(min(seam, seamIn), around));
    [branch] if (front > .5 && abs(e.x) < .030)
    {
        float bevel = smoothstep(.030, .004, abs(e.x)) * smoothstep(.2, .6, n.y);
        Bend(n, -Slope(Edges, uv, float4(1, 0, 0, 0)) * (e.x > 0 ? 1 : -.4), bevel * .55);
    }
    o.Sky *= 1 - .85 * gap; o.Color *= 1 - .7 * gap;

    // Keys sit in their own gaps.
    [branch] if (front > .5 && n.y > .2 && max(e.z, max(mark.y, mark.x)) > -.05)
    {
        [branch] if (e.z > -.046)
        {
            float hole = smoothstep(.012, .003, e.z * -1);
            float lip = smoothstep(.034, .008, abs(e.z + .012));
            Bend(n, Slope(Edges, uv, float4(0, 0, 1, 0)), lip * .35 * (1 - hole));
            o.Sky *= 1 - .93 * hole; o.Color *= 1 - .85 * hole;
        }
        [branch] if (mark.y > -.016)
        {
            float dot_ = smoothstep(-px, px, mark.y);
            Bend(n, Slope(Marks, uv, float4(0, 1, 0, 0)), smoothstep(.016, .002, abs(mark.y)) * .5);
            o.Color *= 1 - .95 * dot_; o.Sky *= 1 - .95 * dot_; o.F0 *= 1 - dot_;
        }
        float sign_ = smoothstep(-px, px, mark.x - .0008);
        [branch] if (plate > .5) o.Color = lerp(o.Color, float3(.22, .235, .27), sign_ * .85);
        else if (mark.x > -.02)
        {
            // The home key: a raised, polished emblem that lights up.
            float rim = smoothstep(.012, .001, abs(mark.x));
            Bend(n, -Slope(Marks, uv, float4(1, 0, 0, 0)), rim * .8);
            o.Rough = lerp(o.Rough, .16, sign_); o.Color = lerp(o.Color, .02, sign_);
            o.Sky *= 1 - .6 * smoothstep(.010, .0, abs(mark.x + .006));
            float lamp = LampColor[19].w;
            o.Light += LampColor[19].rgb * lamp * (sign_ * .55 + 1.6 * smoothstep(.02, 0, abs(mark.x)) * .4);
        }
    }
    // Printing and sockets on the back and the edges.
    if (front < .5 && n.y < -.3) o.Color = lerp(o.Color, float3(.30, .315, .35), smoothstep(-px, px, mark.z) * .75);
    float2 port = float2(abs(s.Own.x), t + .02);
    [branch] if (s.Own.z < -1.12)
    {
        float2 q = abs(port) - float2(.105, .012); float d = length(max(q, 0)) + min(max(q.x, q.y), 0) - .028;
        float open = smoothstep(px, -px, d), ring = smoothstep(.016, .004, abs(d - .008));
        o.Color = lerp(lerp(o.Color, .16, ring * .8), .003, open); o.F0 = lerp(o.F0 + ring * .35, 0, open); o.Rough = lerp(o.Rough, .25, ring); o.Sky *= 1 - .9 * open;
    }
    [branch] if (s.Own.z > .5 && abs(s.Own.x) < .62 && n.z > .35)
    {
        float2 q = float2(s.Own.x, t + .035);
        float jack = length(q) - .040, contact = min(length(q - float2(.17, 0)), length(q + float2(.17, 0))) - .026;
        float open = smoothstep(px, -px, jack), ring = smoothstep(.010, .003, abs(jack - .006));
        float pin = smoothstep(px, -px, contact);
        o.Color = lerp(o.Color, float3(.55, .50, .42), pin); o.F0 = lerp(o.F0, float3(.75, .66, .5), max(pin, ring * .4)); o.Rough = lerp(o.Rough, .28, max(pin, ring));
        o.Color = lerp(o.Color, .002, open); o.F0 = lerp(o.F0, 0, open); o.Sky *= 1 - .95 * open;
    }

    // The light bar: a frosted strip, brightest along its middle.
    float core = saturate(e.w / .028);
    o.Light += Bar.rgb * Bar.w * strip * (.85 + 1.75 * core * core);
    o.Color = lerp(o.Color, Bar.rgb * .2, strip); o.Rough = lerp(o.Rough, .22, strip);

    // Each actuator sends rings over its grip while it plays.
    [branch] if (Hum[0].x + Hum[1].x > .002) [unroll] for (int i = 0; i < 2; i++)
    {
        float far = length(s.Own.xz - Hum[i].zw), wave = Hum[i].x;
        float ringed = pow(saturate(.5 + .5 * sin(far * 21 - Hum[i].y)), 6) * exp(-far * 1.55) * smoothstep(.02, .15, far);
        o.Light += lerp(Bar.rgb, i == 0 ? float3(.05, .9, .75) : float3(.45, .28, 1), .65) * wave * ringed * lerp(1.5, .75, white);
    }
    o.N = n;
    return o;
}

Surface Touch(Seen s, float3 n)
{
    Surface o = (Surface)0;
    o.Color = float3(.0185, .0195, .0225); o.Rough = .43; o.F0 = .04; o.Sky = 1;
    // PlayStation's four signs, pressed into the plate as a fine grain; gone before they could shimmer.
    const float cell = .0605;
    float2 g = s.Own.xz / cell, id = floor(g), q = (frac(g) - .5) * cell;
    float px = PixelOwn, seen = Look.w * saturate(1.4 - px * 95) * smoothstep(.5, .9, n.y);
    [branch] if (seen > 0)
    {
        float kind = floor(Hash(id) * 4) + 1;
        float d = Symbol(q * 6.4, kind) / 6.4 - .0011;
        float line_ = smoothstep(px, -px * .5, d);
        o.Color += float3(.030, .032, .037) * line_ * seen; o.Rough -= .12 * line_ * seen;
    }
    // The finger's press glows from below, strongest in the middle.
    o.Light = Glow.rgb * What.z * .13 * exp(-dot(s.Own.xz - float2(0, -.72), s.Own.xz - float2(0, -.72)) * 2.6);
    o.N = n;
    return o;
}

Surface Key(Seen s, float3 n)
{
    Surface o = (Surface)0;
    float px = max(PixelLocal * .7, 1e-4);
    float top = smoothstep(.55, .85, normalize(mul(float4(n, 0), transpose(Placed)).xyz).y);
    // Clear plastic over a white core: light comes in from every side, so shadows hardly show and the edges shine.
    float3 clear = float3(.70, .72, .77);
    float side = 1 - top, deep = saturate((.030 - s.Local.y) / .05);
    o.Color = clear * (1 - .55 * deep); o.Rough = .34; o.F0 = .05; o.Coat = 1.3; o.Sky = 1 - .8 * deep; o.Clear = .5;
    o.Light = clear * .20 * side * (1 - deep);
    [branch] if (What.y > .5)
    {
        float d = Symbol(s.Local.xz, What.y) - (What.y > 4.5 ? 0 : .0068);
        float ink = smoothstep(px, -px, d) * top;
        o.Color = lerp(o.Color, float3(.115, .122, .15), ink);
        // Pressed, light comes through the plastic and strongest through the sign.
        o.Light += Glow.rgb * What.z * (.62 + 2.6 * ink + .9 * smoothstep(.035, 0, d) * top);
    }
    else o.Light += Glow.rgb * What.z * .85;
    o.Color *= lerp(1, Glow.rgb * .55 + .08, What.z);
    o.N = n;
    return o;
}

Surface Stick(Seen s, float3 n)
{
    Surface o = (Surface)0;
    float r = length(s.Local.xz), a = atan2(s.Local.z, s.Local.x);
    o.Color = float3(.0330, .0340, .0370); o.Rough = .52; o.F0 = .045; o.Sky = lerp(.45, 1, smoothstep(.0, .13, s.Local.y));
    float fine = Look.w * saturate(1.6 - PixelLocal * 90);
    // Ribs round the edge, a fine leather grain on the ring where the thumb lies.
    float side = smoothstep(.256, .262, r) * smoothstep(.095, .11, s.Local.y) * smoothstep(.176, .160, s.Local.y);
    float rib = cos(a * 120) * side * fine;
    n = normalize(n + float3(-sin(a), 0, cos(a)) * rib * .55); o.Sky *= 1 - .3 * side * saturate(-rib);
    float ring = smoothstep(.150, .165, r) * smoothstep(.236, .222, r);
    float2 q = s.Local.xz * 300;
    float2 leather = float2(sin(q.x + 2.1 * sin(q.y * .63)), sin(q.y + 2.3 * sin(q.x * .57)));
    n = normalize(n + float3(leather.x, 0, leather.y) * .10 * ring * fine);
    o.Rough += .10 * ring;
    o.Light = Glow.rgb * What.z * (smoothstep(.022, .0, abs(r - .240)) * smoothstep(.12, .16, s.Local.y) * 1.5 + .04);
    o.N = n;
    return o;
}

Surface Plain(Seen s, float3 n, float kind)
{
    Surface o = (Surface)0;
    o.N = n; o.Sky = 1; o.F0 = .045;
    if (kind < 5.5) { o.Color = .012; o.Rough = .20; float depth = saturate(-s.Local.y / .10); o.Sky = 1 - .97 * depth; o.F0 *= 1 - .9 * depth; }          // the well and its polished lip
    else if (kind < 6.5) { o.Color = .010; o.Rough = .22; o.Sky = .30; }                                                                                  // the ball
    else if (kind < 7.5) { o.Color = float3(.016, .017, .020); o.Rough = .22; o.Coat = .4; o.Light = float3(1, .32, .02) * 1.9 * Look.z; }                // the mute key
    else { o.Color = float3(.0115, .0122, .0145); o.Rough = kind < 8.5 ? .24 : .33; o.Coat = kind < 8.5 ? .5 : .2; o.Light = Glow.rgb * What.z * (.06 + .55 * pow(1 - saturate(abs(n.y)), 2)); }
    return o;
}

float3 Shade(Surface o, Seen s, float3 n, float3 v, float lit)
{
    float facing = saturate(dot(n, v)) + 1e-4;
    float3 key = Toward.xyz, r = reflect(-v, n);
    float open = o.Sky;
    lit = lerp(lit, 1, o.Clear);
    float3 diffuse = Around(n) * open + KeyColor * 1.16 * saturate(dot(n, key) * .92 + .08) * lit * lerp(.55, 1, open);
    float shy = saturate(pow(facing + open, 4 * o.Rough + 1) - 1 + open) * lerp(.35, 1, lit);      // reflections fade in the gaps too
    float3 light = o.Color * diffuse + Reflected(o.F0, o.Rough, facing) * Studio(r, o.Rough) * shy;
    [branch] if (o.Coat > 0) light += Reflected(.04, .07, facing) * Studio(r, .05) * shy * o.Coat;

    // The light bar's two lines shine on what is beside them.
    float3 own = s.Own, on = normalize(o.N), ov = normalize(mul(float4(v, 0), transpose(Turned)).xyz), orr = reflect(-ov, on);
    [unroll] for (int side = -1; side <= 1; side += 2)
    {
        float3 a = float3(side * .925, .20, -1.20), b = float3(side * .835, .355, -.52), d = b - a;
        float3 to = a + d * saturate(dot(own - a, d) / dot(d, d)) + float3(0, .05, 0) - own;
        float far = dot(to, to);
        float3 l = to / sqrt(far + 1e-5);
        light += Bar.rgb * Bar.w * (o.Color * 1.25 * saturate(dot(on, l) * .75 + .25) + o.F0 * 9 * pow(saturate(dot(orr, l)), 10)) * exp(-far * 13) / (1 + far * 22) * lerp(.3, 1, open);
    }
    // Pressed keys light their surroundings.
    [loop] for (int i = 0; i < (int)Look.x; i++)
    {
        float3 to = LampAt[i].xyz + float3(0, .10, 0) - own;
        float far = dot(to, to), reach = LampAt[i].w;
        light += LampColor[i].rgb * LampColor[i].w * (o.Color + .02) * 1.9 * saturate(dot(on, to / sqrt(far + 1e-5)) * .7 + .3) * exp(-far / (reach * reach));
    }
    return light + o.Light;
}

float3 Pixel(Seen s) : SV_Target
{
    float3 n = normalize(s.Normal);
    float kind = What.x;
    PixelOwn = length(fwidth(s.Own)); PixelLocal = length(fwidth(s.Local));
    float2 across = ddx(s.Own.xz) * 222, down = ddy(s.Own.xz) * 222;
    Mip = max(0, .5 * log2(max(dot(across, across), dot(down, down)) + 1e-6));
    Surface o;
    [branch] if (kind < .5) o = Shell(s, n);
    else if (kind < 1.5) o = Touch(s, n);
    else if (kind < 3.5) o = Key(s, n);
    else if (kind < 4.5) o = Stick(s, n);
    else o = Plain(s, n, kind);
    if (kind > .5) o.Sky *= s.Sky;
    float3 world = normalize(mul(float4(o.N, 0), Turned).xyz), flat = normalize(mul(float4(n, 0), Turned).xyz), v = normalize(Eye.xyz - s.World);
    if (dot(world, v) < 0) world = normalize(world - v * dot(world, v) * 1.02);
    float3 light = Shade(o, s, world, v, Lit(s.World, flat, s.Screen.xy));
    return min(light, 12);
}

// ---- After the picture ------------------------------------------------------------------------------------
cbuffer Screen : register(b0) { float4 Step; };     // size of a source pixel; z, w: as each says
Texture2D<float4> Source : register(t0);
Texture2D<float4> Wide : register(t1);
Texture2DMS<float3, 4> Many : register(t0);  // the picture with its four samples, and how far each lies
Texture2DMS<float, 4> Far : register(t1);
SamplerState Edge : register(s0);
struct Quad { float4 Screen : SV_Position; float2 Uv : TEXCOORD0; };
Quad Full(uint i : SV_VertexID)
{
    Quad q; q.Uv = float2((i << 1) & 2, i & 2);
    q.Screen = float4(q.Uv * float2(2, -2) + float2(-1, 1), 0, 1);
    return q;
}
// Only what is brighter than white glows; the alpha channel carries the outline, for the shadow behind it.
float4 Bright(Quad q) : SV_Target
{
    float4 sum = 0;
    [unroll] for (int i = 0; i < 4; i++)
    {
        float3 c = Many.Load(int2(q.Screen.xy), i);
        float top = max(c.r, max(c.g, c.b));
        sum += float4(c * smoothstep(.95, 2.6, top) / (1 + top * .12), Far.Load(int2(q.Screen.xy), i) < 1);
    }
    return sum / 4;
}
float4 Shrink(Quad q) : SV_Target
{
    float4 c = Source.SampleLevel(Edge, q.Uv, 0) * 4;
    [unroll] for (int i = 0; i < 4; i++) c += Source.SampleLevel(Edge, q.Uv + (float2(i & 1, i >> 1) * 2 - 1) * Step.xy, 0);
    return c / 8;
}
float4 Tent(Texture2D<float4> t, float2 uv, float2 e)
{
    float4 c = t.SampleLevel(Edge, uv, 0) * 4;
    c += 2 * (t.SampleLevel(Edge, uv + float2(e.x, 0), 0) + t.SampleLevel(Edge, uv - float2(e.x, 0), 0) + t.SampleLevel(Edge, uv + float2(0, e.y), 0) + t.SampleLevel(Edge, uv - float2(0, e.y), 0));
    c += t.SampleLevel(Edge, uv + e, 0) + t.SampleLevel(Edge, uv - e, 0) + t.SampleLevel(Edge, uv + float2(e.x, -e.y), 0) + t.SampleLevel(Edge, uv + float2(-e.x, e.y), 0);
    return c / 16;
}
float4 Grow(Quad q) : SV_Target { return lerp(Source.SampleLevel(Edge, q.Uv, 0), Tent(Wide, q.Uv, Step.xy), Step.z); }

// Half a film curve, for its contrast, and half a gentler one that leaves black plastic its detail.
float3 Film(float3 x)
{
    float3 a = x * .86, b = x * 1.25;
    return saturate(.5 * a * (2.51 * a + .03) / (a * (2.43 * a + .59) + .14) + .5 * b * (1 + b / 4.8) / (1 + b));
}
float3 Coded(float3 c) { return c < .0031308 ? c * 12.92 : 1.055 * pow(max(c, 1e-6), 1 / 2.4) - .055; }

Texture2D<float4> Glare : register(t2);
Texture2D<float4> Cloud : register(t3);
cbuffer Last : register(b1) { float4 Drop; };       // shadow: offset x, y, darkness; w: glow
float4 Finish(Quad q) : SV_Target
{
    // One strip of the picture: z rows down in it, which is w rows high.
    int2 pixel = int2(q.Screen.xy);
    q.Screen.y += Step.z;
    q.Uv.y = q.Screen.y / Step.w;
    // Each sample counts by how dark it is, so a bright edge stays smooth after the film curve.
    float4 c = 0;
    float weight = 0;
    [branch] if (Cloud.SampleLevel(Edge, q.Uv, 0).a > .0002) [unroll] for (int i = 0; i < 4; i++) // empty all round: nothing to read
    {
        float3 one = Many.Load(pixel, i);
        float there = Far.Load(pixel, i) < 1, w = there / (1 + max(one.r, max(one.g, one.b)));
        c += float4(one * w, there * .25); weight += w;
    }
    c.rgb *= c.a / max(weight, 1e-4);
    float3 glow = 0;
    [unroll] for (int k = 0; k < 4; k++) glow += Glare.SampleLevel(Edge, q.Uv + (float2(k & 1, k >> 1) - .5) * Step.xy, 0).rgb;
    glow *= Drop.w * .25;
    float shadow = saturate(Cloud.SampleLevel(Edge, q.Uv - Drop.xy, 0).a * 1.15);
    shadow = shadow * shadow * Drop.z * (1 - c.a);
    float3 body = c.a > 0 ? Coded(Film(c.rgb / c.a + glow)) * c.a : 0;
    // In the open air light and shadow fade out before the picture ends, so its frame never shows.
    float2 rim = smoothstep(0, .12, min(q.Uv, 1 - q.Uv));
    float open = rim.x * rim.y;
    shadow *= open;
    float3 air = Coded(Film(glow)) * (1 - c.a) * open;
    // Glow in the open air covers as much as it shines, so it looks right on a light panel too.
    float cover = max(air.r, max(air.g, air.b));
    float4 o = float4(body + air, c.a + cover + shadow * (1 - cover));
    float noise = (frac(52.98 * frac(dot(q.Screen.xy, float2(.0671, .00584)))) - .5) / 255;
    o.rgb = min(saturate(o.rgb + noise * (o.a > .01)), o.a);
    return saturate(o);
}
