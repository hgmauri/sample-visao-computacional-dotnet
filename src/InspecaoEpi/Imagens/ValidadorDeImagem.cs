using System.Buffers.Binary;
using System.Security.Cryptography;

namespace InspecaoEpi.Imagens;

public sealed record ImagemRecebida(byte[] Bytes, string MediaType, int Largura, int Altura, string Sha256);

public sealed record ErroDeImagem(int Status, string Mensagem);

/// <summary>
/// Valida a imagem antes de gastar um centavo com o modelo: tipo real (pelos bytes, não pela extensão
/// nem pelo Content-Type que o cliente mandou), tamanho e dimensões. Sem biblioteca de imagem:
/// só lê o cabeçalho de PNG, JPEG e WebP.
/// </summary>
public static class ValidadorDeImagem
{
    public static (ImagemRecebida? Imagem, ErroDeImagem? Erro) Validar(byte[] bytes, OpcoesDeVisao opcoes)
    {
        if (bytes.Length == 0)
            return (null, new(400, "Envie a imagem no campo 'imagem'."));

        if (bytes.Length > opcoes.TamanhoMaximoEmBytes)
            return (null, new(413, $"Imagem maior que {opcoes.TamanhoMaximoEmBytes / 1024 / 1024} MB. Reduza a resolução na câmera."));

        var tipo = DetectarTipo(bytes);
        if (tipo is null)
            return (null, new(415, "Formato não suportado. Use JPEG, PNG ou WebP."));

        var dimensoes = tipo switch
        {
            "image/png" => LerPng(bytes),
            "image/jpeg" => LerJpeg(bytes),
            _ => LerWebp(bytes),
        };

        if (dimensoes is not var (largura, altura) || largura <= 0 || altura <= 0)
            return (null, new(400, "Imagem corrompida: não consegui ler as dimensões."));

        if (largura < opcoes.LadoMinimoEmPixels || altura < opcoes.LadoMinimoEmPixels)
            return (null, new(422, $"Imagem de {largura} x {altura} é pequena demais para ver EPI. Mínimo: {opcoes.LadoMinimoEmPixels} px por lado."));

        var hash = Convert.ToHexStringLower(SHA256.HashData(bytes));
        return (new ImagemRecebida(bytes, tipo, largura, altura, hash), null);
    }

    private static string? DetectarTipo(ReadOnlySpan<byte> b)
    {
        if (b.Length >= 8 && b[..8].SequenceEqual(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }))
            return "image/png";
        if (b.Length >= 3 && b[0] == 0xFF && b[1] == 0xD8 && b[2] == 0xFF)
            return "image/jpeg";
        if (b.Length >= 12 && b[..4].SequenceEqual("RIFF"u8) && b.Slice(8, 4).SequenceEqual("WEBP"u8))
            return "image/webp";
        return null;
    }

    // PNG: assinatura (8) + tamanho do chunk (4) + "IHDR" (4) + largura (4) + altura (4)
    private static (int, int)? LerPng(ReadOnlySpan<byte> b)
    {
        if (b.Length < 24 || !b.Slice(12, 4).SequenceEqual("IHDR"u8))
            return null;
        return (BinaryPrimitives.ReadInt32BigEndian(b.Slice(16, 4)), BinaryPrimitives.ReadInt32BigEndian(b.Slice(20, 4)));
    }

    // JPEG: percorre os marcadores até achar um SOFn (C0 a CF, exceto C4, C8 e CC)
    private static (int, int)? LerJpeg(ReadOnlySpan<byte> b)
    {
        var i = 2;
        while (i + 9 < b.Length)
        {
            if (b[i] != 0xFF) return null;
            var marcador = b[i + 1];
            if (marcador == 0xFF) { i++; continue; }
            var tamanho = BinaryPrimitives.ReadUInt16BigEndian(b.Slice(i + 2, 2));
            if (marcador is >= 0xC0 and <= 0xCF and not 0xC4 and not 0xC8 and not 0xCC)
                return (BinaryPrimitives.ReadUInt16BigEndian(b.Slice(i + 7, 2)), BinaryPrimitives.ReadUInt16BigEndian(b.Slice(i + 5, 2)));
            if (tamanho < 2) return null;
            i += 2 + tamanho;
        }
        return null;
    }

    // WebP: VP8 (com perdas), VP8L (sem perdas) ou VP8X (estendido)
    private static (int, int)? LerWebp(ReadOnlySpan<byte> b)
    {
        if (b.Length < 30) return null;
        var chunk = b.Slice(12, 4);
        if (chunk.SequenceEqual("VP8X"u8))
            return (1 + (b[24] | b[25] << 8 | b[26] << 16), 1 + (b[27] | b[28] << 8 | b[29] << 16));
        if (chunk.SequenceEqual("VP8L"u8))
        {
            var v = BinaryPrimitives.ReadUInt32LittleEndian(b.Slice(21, 4));
            return ((int)(v & 0x3FFF) + 1, (int)((v >> 14) & 0x3FFF) + 1);
        }
        if (chunk.SequenceEqual("VP8 "u8))
            return (BinaryPrimitives.ReadUInt16LittleEndian(b.Slice(26, 2)) & 0x3FFF, BinaryPrimitives.ReadUInt16LittleEndian(b.Slice(28, 2)) & 0x3FFF);
        return null;
    }
}
