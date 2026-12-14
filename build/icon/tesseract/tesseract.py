"""Draws the AG1 tesseract mark from its real coordinates.

A tesseract has 16 corners (+-1, +-1, +-1, +-1). It is brought to three dimensions by perspective along the fourth axis w
(eye at w = D): the cell at w = +1 is nearest and comes out largest, the cell at w = -1 is farthest and comes out smallest and
inside it. That solid is then seen from the corner (1, 1, 1), without perspective, which is the isometric view: each cube shows
as a hexagon, and its nearest and farthest corners both fall on the centre.

Run: python -I tesseract.py <out folder>
"""
import math
import sys

out = sys.argv[1]
D = 8.0 / 3.0                 # inner : outer = (D - 1) / (D + 1) = 5 / 11
S3 = math.sqrt(3.0)


def corner(x, y, z, w, radius):
    """Where a corner lands in a 256 box whose outer hexagon has the given radius."""
    f = D / (D - w)
    unit = radius / (2.0 * D / (D - 1.0))      # the outer hexagon's corner is 2 units * f(+1) from the centre
    u = (x - y) * S3 / 2.0 * f * unit
    v = ((x + y) / 2.0 - z) * f * unit
    return (round(128 + u, 3), round(128 + v, 3))


def pts(points):
    return ' '.join('%s,%s' % p for p in points)


def cube(w, radius):
    c = lambda x, y, z: corner(x, y, z, w, radius)
    return {
        'near': c(1, 1, 1), 'far': c(-1, -1, -1),
        'T': c(-1, -1, 1), 'UR': c(1, -1, 1), 'LR': c(1, -1, -1), 'B': c(1, 1, -1), 'LL': c(-1, 1, -1), 'UL': c(-1, 1, 1),
    }


def grad(name, a, b, c0, c1):
    return ('<linearGradient id="%s" gradientUnits="userSpaceOnUse" x1="%s" y1="%s" x2="%s" y2="%s"><stop offset="0" stop-color="%s"/>'
            '<stop offset="1" stop-color="%s"/></linearGradient>') % (name, a[0], a[1], b[0], b[1], c0, c1)


def stretch(inner, outer, by=8.0):
    """The segment from an inner corner to the matching outer corner, made longer by the same length at both ends."""
    dx, dy = outer[0] - 128.0, outer[1] - 128.0
    length = math.hypot(dx, dy)
    ux, uy = dx / length, dy / length
    return ((round(inner[0] - ux * by, 3), round(inner[1] - uy * by, 3)), (round(outer[0] + ux * by, 3), round(outer[1] + uy * by, 3)))


def mid(a, b):
    return (round((a[0] + b[0]) / 2, 2), round((a[1] + b[1]) / 2, 2))


def mark(radius, tones, lines=True, line_width=1.4):
    """The open outer cube (its three far faces), the solid inner cube (its three near faces), and the edges between them."""
    o, i = cube(1, radius), cube(-1, radius)
    c = (128, 128)
    defs = [
        grad('wallLeft', mid(o['UL'], o['LL']), mid(c, o['T']), *tones['wallLeft']),
        grad('wallRight', mid(o['UR'], o['LR']), mid(c, o['T']), *tones['wallRight']),
        grad('floor', c, o['B'], *tones['floor']),
        grad('top', i['T'], c, *tones['top']),
        grad('left', i['UL'], i['B'], *tones['left']),
        grad('right', i['UR'], i['B'], *tones['right']),
    ]
    body = [
        # the nearest cell, open toward us: the far faces x = -1 (left wall), y = -1 (right wall), z = -1 (floor)
        '<polygon points="%s" fill="url(#wallLeft)"/>' % pts([c, o['T'], o['UL'], o['LL']]),
        '<polygon points="%s" fill="url(#wallRight)"/>' % pts([c, o['T'], o['UR'], o['LR']]),
        '<polygon points="%s" fill="url(#floor)"/>' % pts([c, o['LL'], o['B'], o['LR']]),
    ]
    if lines:
        far, near = tones['lineFar'], tones['lineNear']
        # Each line is drawn longer than the edge it stands for and then cut: at the outer end by the outer cube's own
        # outline, so its tip is exactly the corner, and at the inner end by the solid cube drawn over it. A line that
        # simply stopped at the corner would show its square end past the two edges that meet there.
        defs.append('<clipPath id="outline"><polygon points="%s"/></clipPath>' % pts([o['T'], o['UR'], o['LR'], o['B'], o['LL'], o['UL']]))
        body.append('<g stroke-width="%s" stroke-linecap="butt" fill="none" clip-path="url(#outline)">' % line_width)
        # six of the eight edges along w show (the other two fall on the centre). Those to T, LL, LR end at far corners of
        # the outer cell and lie on its far edges; those to UL, UR, B end at near corners and lie on its near edges.
        for names, tone in ((('T', 'LL', 'LR'), far), (('UL', 'UR', 'B'), near)):
            for name in names:
                a, b = stretch(i[name], o[name])
                body.append('<line x1="%s" y1="%s" x2="%s" y2="%s" stroke="%s"/>' % (a[0], a[1], b[0], b[1], tone))
        body.append('</g>')
    body += [
        # the farthest cell, solid: its near faces z = +1 (top), y = +1 (left), x = +1 (right)
        '<polygon points="%s" fill="url(#top)"/>' % pts([c, i['UL'], i['T'], i['UR']]),
        '<polygon points="%s" fill="url(#left)"/>' % pts([c, i['UL'], i['LL'], i['B']]),
        '<polygon points="%s" fill="url(#right)"/>' % pts([c, i['UR'], i['LR'], i['B']]),
    ]
    return defs, body


def icon(radius, tones, tile, lines=True, line_width=1.4, note=''):
    defs, body = mark(radius, tones, lines, line_width)
    return ('<svg xmlns="http://www.w3.org/2000/svg" width="1024" height="1024" viewBox="0 0 256 256">\n<!-- %s -->\n<defs>\n%s\n</defs>\n%s\n%s\n</svg>\n'
            % (note, '\n'.join(defs), tile, '\n'.join(body)))


TILE_LARGE = ('<rect x="8" y="8" width="240" height="240" rx="56" fill="#0a0a0b"/>\n'
              '<rect x="8.75" y="8.75" width="238.5" height="238.5" rx="55.25" fill="none" stroke="#ffffff" stroke-opacity="0.07" stroke-width="1.5"/>')
TILE_SMALL = ('<rect x="4" y="4" width="248" height="248" rx="56" fill="#0a0a0b"/>\n'
              '<rect x="8" y="8" width="240" height="240" rx="52" fill="none" stroke="#ffffff" stroke-opacity="0.08" stroke-width="8"/>')

# Light comes from the upper left and the front. Faces that look up are lightest, faces that look left are next, faces that
# look right are in shade. The near cell is the bright one; the far cell, deep inside, is muted.
SHELL = {
    'floor': ('#dcdce0', '#fafafa'), 'wallRight': ('#b9b9be', '#8f8f95'), 'wallLeft': ('#6b6b70', '#4a4a4f'),
    'top': ('#5a5a5f', '#4c4c51'), 'left': ('#3a3a3e', '#2c2c30'), 'right': ('#1f1f22', '#161618'),
    'lineFar': '#2a2a2d', 'lineNear': '#0f0f10',
}
# The other reading: a lit solid deep inside a dark open cell.
CORE = {
    'floor': ('#343437', '#8e8e93'), 'wallRight': ('#333336', '#18181a'), 'wallLeft': ('#66666b', '#343437'),
    'top': ('#ffffff', '#eeeef0'), 'left': ('#d4d4d8', '#b0b0b5'), 'right': ('#a0a0a6', '#77777d'),
    'lineFar': '#77777c', 'lineNear': '#d6d6da',
}

for name, tones in (('shell', SHELL), ('core', CORE)):
    open('%s/%s-large.svg' % (out, name), 'w', encoding='utf-8', newline='\n').write(
        icon(88, tones, TILE_LARGE, note='AG1 tesseract, %s variant, generated by tesseract.py' % name))
    open('%s/%s-small.svg' % (out, name), 'w', encoding='utf-8', newline='\n').write(
        icon(104, tones, TILE_SMALL, lines=False, note='AG1 tesseract for 32 px and below, %s variant, generated by tesseract.py' % name))
print('ok')
