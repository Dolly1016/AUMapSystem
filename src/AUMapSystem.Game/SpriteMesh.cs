using AUMapSystem.Imaging;
using AssetsTools.NET;

namespace AUMapSystem.Game;

/// <summary>
/// スプライトを、ゲームと同じく、スプライトのメッシュ（三角形）で描いて画像にする。
/// ゲームのスプライトはテクスチャ（スプライトシート・アトラス）に、画像の形に沿った多角形で詰めて置かれている。
/// テクスチャの矩形（textureRect）をそのまま切り出すと、透明な所に隣の画像の画素が入るので、メッシュの外は透明にする。
///   出力の大きさ   スプライトの矩形（m_Rect）。基準点（m_Pivot）はその中の割合
///   画素           画素の中心を含む三角形の UV で、テクスチャの画素を拾う（最近傍。等倍なので元の画素のまま）
/// </summary>
public static class SpriteMesh
{
    public static SpriteImage Render(AssetTypeValueField sprite, Func<long, (int W, int H, byte[] Rgba)> texture)
    {
        var name = sprite["m_Name"].AsString;
        var rect = sprite["m_Rect"];
        int w = Math.Max(1, (int)Math.Round(rect["width"].AsFloat)), h = Math.Max(1, (int)Math.Round(rect["height"].AsFloat));
        float px = sprite["m_Pivot"]["x"].AsFloat, py = sprite["m_Pivot"]["y"].AsFloat, ppu = sprite["m_PixelsToUnits"].AsFloat;
        var rd = sprite["m_RD"];
        if (rd["texture"]["m_FileID"].AsInt != 0) throw new InvalidDataException("テクスチャが別のファイルにあります");
        var tex = texture(rd["texture"]["m_PathID"].AsLong);
        var (pos, uv) = Vertices(rd["m_VertexData"]);
        var idx = Indices(rd["m_IndexBuffer"]);
        // UV が入っていない画像（どれも 0。自分だけのテクスチャを持つ部屋の画像など）は、テクスチャの矩形（textureRect）から位置を決める:
        // 出力の画素 (x, y) は、テクスチャの (textureRect.x + x − textureRectOffset.x, textureRect.y + y − textureRectOffset.y)
        if (uv.All(t => t.X == 0 && t.Y == 0))
        {
            var tr = rd["textureRect"]; var to = rd["textureRectOffset"];
            float rx = tr["x"].AsFloat - to["x"].AsFloat, ry = tr["y"].AsFloat - to["y"].AsFloat;
            uv = pos.Select(v => ((v.X * ppu + px * w + rx) / tex.W, (v.Y * ppu + py * h + ry) / tex.H)).ToArray();
        }

        var im = new Rgba8Image(w, h);
        // 頂点の位置（基準点からのワールド単位）→ 出力の画素の座標（左下が 0）
        var p = pos.Select(v => (X: v.X * ppu + px * w, Y: v.Y * ppu + py * h)).ToArray();
        for (int t = 0; t + 2 < idx.Length; t += 3)
        {
            int a = idx[t], b = idx[t + 1], c = idx[t + 2];
            var (ax, ay) = p[a]; var (bx, by) = p[b]; var (cx, cy) = p[c];
            double area = (bx - ax) * (cy - ay) - (cx - ax) * (by - ay);
            if (Math.Abs(area) < 1e-12) continue;
            int x0 = Math.Max(0, (int)Math.Floor(Math.Min(ax, Math.Min(bx, cx)))), x1 = Math.Min(w - 1, (int)Math.Ceiling(Math.Max(ax, Math.Max(bx, cx))));
            int y0 = Math.Max(0, (int)Math.Floor(Math.Min(ay, Math.Min(by, cy)))), y1 = Math.Min(h - 1, (int)Math.Ceiling(Math.Max(ay, Math.Max(by, cy))));
            for (int y = y0; y <= y1; y++)
                for (int x = x0; x <= x1; x++)
                {
                    double qx = x + 0.5, qy = y + 0.5;
                    double l1 = ((cx - bx) * (qy - by) - (cy - by) * (qx - bx)) / area;
                    double l2 = ((ax - cx) * (qy - cy) - (ay - cy) * (qx - cx)) / area;
                    double l3 = 1 - l1 - l2;
                    const double eps = -1e-6;
                    if (l1 < eps || l2 < eps || l3 < eps) continue;
                    double u = l1 * uv[a].X + l2 * uv[b].X + l3 * uv[c].X, v = l1 * uv[a].Y + l2 * uv[b].Y + l3 * uv[c].Y;
                    int tx = Math.Clamp((int)Math.Floor(u * tex.W), 0, tex.W - 1), ty = Math.Clamp((int)Math.Floor(v * tex.H), 0, tex.H - 1);
                    Buffer.BlockCopy(tex.Rgba, (ty * tex.W + tx) * 4, im.Data, ((h - 1 - y) * w + x) * 4, 4);   // 出力は上の行から
                }
        }
        return new SpriteImage(name, im, ppu, px, py, 1f);
    }

    /// <summary>
    /// 頂点の位置（チャンネル 0）と UV（チャンネル 4）。頂点のデータは、ストリームごとに頂点を並べ、ストリームは 16 バイト境界から始まる。
    /// スプライトの頂点は float（形式 0）
    /// </summary>
    static ((float X, float Y)[] Pos, (float X, float Y)[] Uv) Vertices(AssetTypeValueField vd)
    {
        int n = (int)vd["m_VertexCount"].AsUInt;
        var data = vd["m_DataSize"].AsByteArray;
        var channels = vd["m_Channels"]["Array"].Children
            .Select(c => (Stream: c["stream"].AsInt, Offset: c["offset"].AsInt, Format: c["format"].AsInt, Dim: c["dimension"].AsInt & 0xF)).ToList();
        int streams = channels.Where(c => c.Dim > 0).Select(c => c.Stream).DefaultIfEmpty(0).Max() + 1;
        var stride = new int[streams]; var start = new int[streams];
        foreach (var c in channels.Where(c => c.Dim > 0))
        {
            if (c.Format != 0) throw new InvalidDataException($"頂点の形式 {c.Format} は読めません（float だけ）");
            stride[c.Stream] = Math.Max(stride[c.Stream], c.Offset + 4 * c.Dim);
        }
        for (int s = 1, at = 0; s < streams; s++) { at += stride[s - 1] * n; at = (at + 15) & ~15; start[s] = at; }
        (float, float)[] Read(int ch)
        {
            var c = channels[ch];
            if (c.Dim < 2) throw new InvalidDataException($"頂点のチャンネル {ch} がありません");
            return Enumerable.Range(0, n).Select(i =>
            {
                int o = start[c.Stream] + i * stride[c.Stream] + c.Offset;
                return (BitConverter.ToSingle(data, o), BitConverter.ToSingle(data, o + 4));
            }).ToArray();
        }
        return (Read(0), Read(4));
    }

    static ushort[] Indices(AssetTypeValueField ib)
    {
        var bytes = !ib["Array"].IsDummy && ib["Array"].Value?.ValueType == AssetValueType.ByteArray ? ib["Array"].AsByteArray
                  : ib.Value?.ValueType == AssetValueType.ByteArray ? ib.AsByteArray
                  : ib["Array"].Children.Select(x => (byte)x.AsUInt).ToArray();
        var outp = new ushort[bytes.Length / 2];
        for (int i = 0; i < outp.Length; i++) outp[i] = BitConverter.ToUInt16(bytes, i * 2);
        return outp;
    }
}
