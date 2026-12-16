using System.Globalization;

namespace ESeriesWiring.Core.Diagrams;

public readonly record struct DiagramPoint(double X, double Y);

/// <summary>Reads an outline as lines from point to point; a curve becomes a few short ones.</summary>
static class PathReader
{
    const int CurveParts = 6;

    /// <summary>One list per pen stroke. Reading stops at something that is not a path, like a browser does.</summary>
    public static List<List<DiagramPoint>> Read(string path, double[]? matrix)
    {
        var strokes = new List<List<DiagramPoint>>();
        List<DiagramPoint>? stroke = null;
        int at = 0;
        char command = '\0';
        double x = 0, y = 0, startX = 0, startY = 0;
        // The control point a smooth curve continues from
        double smoothX = 0, smoothY = 0;
        char before = '\0';
        Span<double> v = stackalloc double[7];

        while (true)
        {
            Skip();
            if (at >= path.Length)
                break;
            if (char.IsAsciiLetter(path[at]))
                command = path[at++];
            else if (command is '\0' or 'Z' or 'z')
                break;
            bool relative = char.IsAsciiLetterLower(command);
            double ox = relative ? x : 0, oy = relative ? y : 0;
            char kind = char.ToUpperInvariant(command);
            if (kind == 'Z')
            {
                LineTo(startX, startY);
                stroke = null;
                before = kind;
                continue;
            }
            int count = kind switch { 'M' or 'L' or 'T' => 2, 'H' or 'V' => 1, 'C' => 6, 'S' or 'Q' => 4, 'A' => 7, _ => 0 };
            bool complete = count > 0;
            for (int i = 0; i < count && complete; i++)
                complete = Next(flag: kind == 'A' && i is 3 or 4, out v[i]);
            if (!complete)
                break;
            switch (kind)
            {
                case 'M':
                    x = startX = ox + v[0];
                    y = startY = oy + v[1];
                    stroke = null;
                    // More pairs after a move are lines
                    command = relative ? 'l' : 'L';
                    break;
                case 'L':
                    LineTo(ox + v[0], oy + v[1]);
                    break;
                case 'H':
                    LineTo(ox + v[0], y);
                    break;
                case 'V':
                    LineTo(x, oy + v[0]);
                    break;
                case 'C':
                    Curve(ox + v[0], oy + v[1], ox + v[2], oy + v[3], ox + v[4], oy + v[5]);
                    break;
                case 'S':
                {
                    var (fromX, fromY) = before is 'C' or 'S' ? (2 * x - smoothX, 2 * y - smoothY) : (x, y);
                    Curve(fromX, fromY, ox + v[0], oy + v[1], ox + v[2], oy + v[3]);
                    break;
                }
                case 'Q':
                    Curve(x + (ox + v[0] - x) * 2 / 3, y + (oy + v[1] - y) * 2 / 3, ox + v[2] + (v[0] - v[2]) * 2 / 3, oy + v[3] + (v[1] - v[3]) * 2 / 3, ox + v[2], oy + v[3]);
                    break;
                case 'T':
                    LineTo(ox + v[0], oy + v[1]);
                    break;
                case 'A':
                    // Where it ends is all that matters: no wire is drawn with it
                    LineTo(ox + v[5], oy + v[6]);
                    break;
            }
            before = kind;
        }
        return strokes;

        void LineTo(double toX, double toY)
        {
            if (stroke == null)
                strokes.Add(stroke = [Place(x, y)]);
            stroke.Add(Place(toX, toY));
            x = toX;
            y = toY;
        }

        void Curve(double ax, double ay, double bx, double by, double toX, double toY)
        {
            double fromX = x, fromY = y;
            for (int i = 1; i <= CurveParts; i++)
            {
                double t = (double)i / CurveParts, u = 1 - t;
                LineTo(u * u * u * fromX + 3 * u * u * t * ax + 3 * u * t * t * bx + t * t * t * toX,
                    u * u * u * fromY + 3 * u * u * t * ay + 3 * u * t * t * by + t * t * t * toY);
            }
            (smoothX, smoothY) = (bx, by);
        }

        DiagramPoint Place(double px, double py) =>
            matrix is { } m ? new(px * m[0] + py * m[2] + m[4], px * m[1] + py * m[3] + m[5]) : new(px, py);

        void Skip()
        {
            while (at < path.Length && (char.IsWhiteSpace(path[at]) || path[at] == ','))
                at++;
        }

        bool Next(bool flag, out double value)
        {
            Skip();
            int start = at;
            if (flag && at < path.Length)
            {
                at++;
            }
            else
            {
                if (at < path.Length && path[at] is '-' or '+')
                    at++;
                bool dot = false;
                while (at < path.Length && (char.IsAsciiDigit(path[at]) || path[at] == '.' && !dot))
                    dot |= path[at++] == '.';
                if (at < path.Length - 1 && path[at] is 'e' or 'E' && (char.IsAsciiDigit(path[at + 1]) || path[at + 1] is '-' or '+'))
                {
                    at += 2;
                    while (at < path.Length && char.IsAsciiDigit(path[at]))
                        at++;
                }
            }
            return double.TryParse(path.AsSpan(start, at - start), NumberStyles.Float, CultureInfo.InvariantCulture, out value);
        }
    }
}
