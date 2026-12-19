namespace KotorinToys;

// 一覧や公開情報など、メモリに展開する小さな応答専用。
// 超過時の扱い（取得失敗または制限判定の対象外）は呼出側で決める。
internal static class BoundedHttpBody
{
    internal static async Task<byte[]?> Read(HttpContent content, int limit, CancellationToken token)
    {
        if (content.Headers.ContentLength > limit) return null;

        await using var stream = await content.ReadAsStreamAsync(token).ConfigureAwait(false);
        using var result = new MemoryStream();
        var buffer = new byte[8192];
        while (true)
        {
            var count = await stream.ReadAsync(buffer, token).ConfigureAwait(false);
            if (count == 0) return result.ToArray();
            if (result.Length + count > limit) return null;
            result.Write(buffer, 0, count);
        }
    }
}
