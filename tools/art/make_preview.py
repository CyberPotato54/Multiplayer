"""Original preview art for the LordRevan Multiplayer fork: one shared planet, three colonies, one server."""
import math
import random
import sys

W, H = 1024, 576
CX, CY, R = 600, 1250, 850  # planet circle; its limb crosses y=400 at x=600

out = sys.argv[1]
rnd = random.Random(5708)

def limb(x, r=R):
    return CY - math.sqrt(r * r - (x - CX) ** 2)

stars = []
for _ in range(90):
    x, y = rnd.uniform(0, W), rnd.uniform(0, 380)
    if 40 < x < 660 and 90 < y < 290:  # keep the title area calm
        continue
    s = rnd.choice([0.6, 0.8, 1.0, 1.0, 1.4, 1.8])
    o = rnd.uniform(0.25, 0.85)
    stars.append(f'<circle cx="{x:.1f}" cy="{y:.1f}" r="{s}" fill="#dff3ff" opacity="{o:.2f}"/>')

colonies = [(400, "#f2a33a"), (600, "#3fd0c9"), (800, "#e0607e")]
SAT = (884, 116)

def colony(x, color):
    y = limb(x)
    ang = math.degrees(math.asin((x - CX) / R))
    return f'''
  <g transform="translate({x:.1f},{y:.1f}) rotate({ang:.2f})">
    <ellipse cx="0" cy="2" rx="30" ry="6" fill="#000" opacity="0.35"/>
    <path d="M-22,0 L-11,-12 L11,-12 L22,0 Z" fill="#1d2a33" stroke="{color}" stroke-width="2.5" stroke-linejoin="round"/>
    <rect x="-7" y="-26" width="14" height="14" rx="2" fill="{color}"/>
    <line x1="0" y1="-26" x2="0" y2="-70" stroke="#e9f1f4" stroke-width="3" stroke-linecap="round"/>
    <path d="M1.5,-70 L30,-61 L1.5,-52 Z" fill="{color}"/>
    <circle cx="0" cy="-72" r="3.2" fill="#e9f1f4"/>
  </g>'''

# signal lines from the server node to each flag top
signals = []
for x, color in colonies:
    y = limb(x)
    ang = math.asin((x - CX) / R)
    tx, ty = x + 72 * math.sin(ang), y - 72 * math.cos(ang)
    signals.append(
        f'<line x1="{SAT[0]}" y1="{SAT[1]}" x2="{tx:.1f}" y2="{ty:.1f}" stroke="{color}" '
        f'stroke-width="1.6" stroke-dasharray="2 7" stroke-linecap="round" opacity="0.75"/>')

r2 = 872
route = (f'M{400},{limb(400, r2):.1f} A{r2},{r2} 0 0 1 {800},{limb(800, r2):.1f}')

svg = f'''<svg xmlns="http://www.w3.org/2000/svg" width="{W}" height="{H}" viewBox="0 0 {W} {H}">
  <defs>
    <radialGradient id="sky" cx="0.7" cy="0.85" r="1.0">
      <stop offset="0" stop-color="#1c3b4a"/>
      <stop offset="0.45" stop-color="#0f2230"/>
      <stop offset="1" stop-color="#070d14"/>
    </radialGradient>
    <radialGradient id="ground" cx="0.42" cy="0.0" r="0.75">
      <stop offset="0" stop-color="#b9764a"/>
      <stop offset="0.35" stop-color="#8a4f33"/>
      <stop offset="0.8" stop-color="#4a2a20"/>
      <stop offset="1" stop-color="#2a1915"/>
    </radialGradient>
    <linearGradient id="shade" x1="0" y1="0" x2="1" y2="0">
      <stop offset="0" stop-color="#000" stop-opacity="0.55"/>
      <stop offset="0.35" stop-color="#000" stop-opacity="0"/>
      <stop offset="0.8" stop-color="#000" stop-opacity="0"/>
      <stop offset="1" stop-color="#000" stop-opacity="0.35"/>
    </linearGradient>
    <filter id="glow" x="-20%" y="-20%" width="140%" height="140%">
      <feGaussianBlur stdDeviation="9"/>
    </filter>
    <filter id="soft" x="-50%" y="-50%" width="200%" height="200%">
      <feGaussianBlur stdDeviation="4"/>
    </filter>
    <clipPath id="planet"><circle cx="{CX}" cy="{CY}" r="{R}"/></clipPath>
  </defs>

  <rect width="{W}" height="{H}" fill="url(#sky)"/>
  {''.join(stars)}

  <!-- atmosphere -->
  <circle cx="{CX}" cy="{CY}" r="{R + 6}" fill="none" stroke="#5fe0d6" stroke-width="16" opacity="0.35" filter="url(#glow)"/>
  <!-- planet -->
  <circle cx="{CX}" cy="{CY}" r="{R}" fill="url(#ground)"/>
  <g clip-path="url(#planet)" opacity="0.5">
    <ellipse cx="250" cy="520" rx="160" ry="34" fill="#6e3d29"/>
    <ellipse cx="700" cy="470" rx="120" ry="20" fill="#a86a43"/>
    <ellipse cx="930" cy="545" rx="140" ry="30" fill="#5c3324"/>
    <ellipse cx="520" cy="555" rx="90" ry="16" fill="#c08657"/>
    <ellipse cx="120" cy="590" rx="140" ry="30" fill="#3d2219"/>
  </g>
  <rect x="0" y="380" width="{W}" height="{H - 380}" fill="url(#shade)" clip-path="url(#planet)"/>
  <circle cx="{CX}" cy="{CY}" r="{R}" fill="none" stroke="#f3c79a" stroke-width="1.5" opacity="0.6"/>

  <!-- the route that ties the colonies together -->
  <path d="{route}" fill="none" stroke="#f4e6d3" stroke-width="2" stroke-dasharray="9 8" opacity="0.55"/>

  <!-- server node and its signals -->
  {''.join(signals)}
  <g transform="translate({SAT[0]},{SAT[1]})">
    <circle r="34" fill="#5fe0d6" opacity="0.18" filter="url(#soft)"/>
    <path d="M-40,-30 A50,50 0 0 1 -40,30" fill="none" stroke="#5fe0d6" stroke-width="2" opacity="0.35" transform="rotate(-45)"/>
    <path d="M-56,-42 A70,70 0 0 1 -56,42" fill="none" stroke="#5fe0d6" stroke-width="2" opacity="0.2" transform="rotate(-45)"/>
    <rect x="-34" y="-5" width="18" height="10" rx="1.5" fill="#2b4a58" stroke="#8fe9e2" stroke-width="1.5"/>
    <rect x="16" y="-5" width="18" height="10" rx="1.5" fill="#2b4a58" stroke="#8fe9e2" stroke-width="1.5"/>
    <rect x="-13" y="-13" width="26" height="26" rx="5" fill="#16323d" stroke="#8fe9e2" stroke-width="2"/>
    <circle cx="-5" cy="-4" r="2.4" fill="#f2a33a"/>
    <circle cx="5" cy="-4" r="2.4" fill="#3fd0c9"/>
    <circle cx="0" cy="5" r="2.4" fill="#e0607e"/>
  </g>

  {''.join(colony(x, c) for x, c in colonies)}

  <!-- title -->
  <g font-family="Bahnschrift, 'Segoe UI', Arial, sans-serif">
    <text x="62" y="168" font-size="96" font-weight="700" letter-spacing="3" fill="#eef4f6">MULTIPLAYER</text>
    <text x="66" y="214" font-size="27" fill="#a9d5da" letter-spacing="1">One shared world. Every friend runs their own colony.</text>
    <g transform="translate(66,238)">
      <rect width="258" height="34" rx="17" fill="#f2a33a" opacity="0.14" stroke="#f2a33a" stroke-opacity="0.7" stroke-width="1.5"/>
      <text x="129" y="23" font-size="17" font-weight="600" fill="#f6c98a" text-anchor="middle" letter-spacing="2.5">LORDREVAN FORK</text>
    </g>
  </g>
</svg>
'''

with open(out, "w", encoding="utf-8") as f:
    f.write(svg)
print("wrote", out)
