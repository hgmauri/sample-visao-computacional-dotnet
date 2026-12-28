using System.Buffers.Binary;
using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

// Cenários de ponta a ponta contra a API rodando com o modelo simulado.
// As imagens são PNGs gerados aqui, com um chunk de texto "cenario" que o simulador lê.
// Uso: dotnet run --project src/Cenarios [urlDaApi]
var api = args.ElementAtOrDefault(0) ?? "http://localhost:5600";
const string ApiKey = "API-KEY-FALSA-SO-PARA-DEMO";

using var http = new HttpClient { BaseAddress = new Uri(api), Timeout = TimeSpan.FromSeconds(30) };
http.DefaultRequestHeaders.Add("X-Api-Key", ApiKey);
var resultados = new List<(string Cenario, bool Passou, string Detalhe)>();

async Task Cenario(string nome, Func<Task<(bool, string)>> teste)
{
    try
    {
        var (passou, detalhe) = await teste();
        resultados.Add((nome, passou, detalhe));
    }
    catch (Exception ex)
    {
        resultados.Add((nome, false, ex.GetType().Name + ": " + ex.Message));
    }
}

async Task<(HttpStatusCode Status, JsonNode? Corpo)> Inspecionar(byte[]? imagem, string? area, string nomeDoArquivo = "foto.png", HttpClient? cliente = null)
{
    using var form = new MultipartFormDataContent();
    if (imagem is not null)
    {
        var arquivo = new ByteArrayContent(imagem);
        arquivo.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        form.Add(arquivo, "imagem", nomeDoArquivo);
    }
    if (area is not null) form.Add(new StringContent(area), "area");
    form.Add(new StringContent("cam-07"), "camera");

    var resposta = await (cliente ?? http).PostAsync("/inspecoes", form);
    var texto = await resposta.Content.ReadAsStringAsync();
    return (resposta.StatusCode, string.IsNullOrWhiteSpace(texto) ? null : JsonNode.Parse(texto));
}

string Decisao(JsonNode? corpo) => corpo?["inspecao"]?["decisao"]?.GetValue<string>() ?? "?";
string Motivos(JsonNode? corpo) => string.Join(" | ", corpo?["inspecao"]?["motivos"]?.AsArray().Select(m => m!.GetValue<string>()) ?? []);
string Id(JsonNode? corpo) => corpo!["inspecao"]!["id"]!.GetValue<string>();

// ---------- Cenários ----------

await Cenario("Sem X-Api-Key: 401", async () =>
{
    using var semChave = new HttpClient { BaseAddress = new Uri(api) };
    var (status, _) = await Inspecionar(Png.Criar("conforme"), "obra-geral", cliente: semChave);
    return (status == HttpStatusCode.Unauthorized, $"status {(int)status}");
});

await Cenario("Todos com EPI na obra: Conforme", async () =>
{
    var (status, corpo) = await Inspecionar(Png.Criar("conforme"), "obra-geral");
    var pessoas = corpo?["inspecao"]?["resultado"]?["pessoas"]?.AsArray().Count;
    return (status == HttpStatusCode.OK && Decisao(corpo) == "Conforme" && pessoas == 2, $"{Decisao(corpo)}, {pessoas} pessoas");
});

string? idSemCapacete = null;
await Cenario("Pessoa sem capacete: NaoConforme com o motivo", async () =>
{
    var (_, corpo) = await Inspecionar(Png.Criar("sem-capacete"), "obra-geral");
    idSemCapacete = Id(corpo);
    return (Decisao(corpo) == "NaoConforme" && Motivos(corpo).Contains("Pessoa 2 sem capacete", StringComparison.Ordinal), Motivos(corpo));
});

await Cenario("Sem óculos na obra geral: Conforme (óculos não é exigido ali)", async () =>
{
    var (_, corpo) = await Inspecionar(Png.Criar("sem-oculos"), "obra-geral");
    return (Decisao(corpo) == "Conforme", Decisao(corpo));
});

await Cenario("Sem óculos no corte e solda: NaoConforme", async () =>
{
    var (_, corpo) = await Inspecionar(Png.Criar("sem-oculos"), "corte-e-solda");
    return (Decisao(corpo) == "NaoConforme" && Motivos(corpo).Contains("óculos de proteção", StringComparison.Ordinal), Motivos(corpo));
});

string? idBaixaConfianca = null;
await Cenario("Confiança baixa: RevisaoHumana", async () =>
{
    var (_, corpo) = await Inspecionar(Png.Criar("baixa-confianca"), "obra-geral");
    idBaixaConfianca = Id(corpo);
    return (Decisao(corpo) == "RevisaoHumana" && Motivos(corpo).Contains("abaixo do limiar", StringComparison.Ordinal), Motivos(corpo));
});

await Cenario("Foto escura: RevisaoHumana pedindo nova captura", async () =>
{
    var (_, corpo) = await Inspecionar(Png.Criar("escura"), "obra-geral");
    return (Decisao(corpo) == "RevisaoHumana" && Motivos(corpo).Contains("nova captura", StringComparison.Ordinal), Motivos(corpo));
});

await Cenario("De costas no corte e solda: óculos não visível vai para revisão, não vira falta", async () =>
{
    var (_, corpo) = await Inspecionar(Png.Criar("de-costas"), "corte-e-solda");
    return (Decisao(corpo) == "RevisaoHumana" && Motivos(corpo).Contains("não visível", StringComparison.Ordinal), Motivos(corpo));
});

await Cenario("Área vazia: Conforme", async () =>
{
    var (_, corpo) = await Inspecionar(Png.Criar("sem-pessoas"), "almoxarifado");
    return (Decisao(corpo) == "Conforme" && Motivos(corpo).Contains("Nenhuma pessoa", StringComparison.Ordinal), Motivos(corpo));
});

await Cenario("Caixa fora da imagem e confiança 1.4: corrigidas e avisadas", async () =>
{
    var (_, corpo) = await Inspecionar(Png.Criar("caixa-fora"), "obra-geral");
    var r = corpo?["inspecao"]?["resultado"];
    var pessoas = r?["pessoas"]?.AsArray();
    var caixa = pessoas?[0]?["caixa"];
    var ok = pessoas?.Count == 1 && r?["confianca"]?.GetValue<double>() == 1
        && caixa?["x"]?.GetValue<int>() + caixa?["largura"]?.GetValue<int>() <= 640
        && caixa?["y"]?.GetValue<int>() + caixa?["altura"]?.GetValue<int>() <= 480
        && Motivos(corpo).Contains("descartada", StringComparison.Ordinal);
    return (ok, Motivos(corpo));
});

await Cenario("Modelo responde fora do formato: RevisaoHumana, sem erro 500", async () =>
{
    var (status, corpo) = await Inspecionar(Png.Criar("json-invalido"), "obra-geral");
    return (status == HttpStatusCode.OK && Decisao(corpo) == "RevisaoHumana" && Motivos(corpo).Contains("fora do formato", StringComparison.Ordinal), Motivos(corpo));
});

await Cenario("O modelo recebe a imagem com detail e as dimensões no prompt", async () =>
{
    var (_, corpo) = await Inspecionar(Png.Criar("eco"), "obra-geral");
    var obs = corpo?["inspecao"]?["resultado"]?["observacoes"]?.GetValue<string>() ?? "";
    var ok = obs.Contains("detail=high", StringComparison.Ordinal) && obs.Contains("mediaType=image/png", StringComparison.Ordinal)
        && obs.Contains("640 x 480", StringComparison.Ordinal) && obs.Contains("obra-geral", StringComparison.Ordinal);
    return (ok, obs);
});

await Cenario("Mesma foto de novo: devolve do cache sem chamar o modelo", async () =>
{
    var imagem = Png.Criar("conforme", cor: 77);
    var (_, primeira) = await Inspecionar(imagem, "obra-geral");
    var antes = (await http.GetFromJsonNode("/saude"))!["chamadasAoModeloSimulado"]!.GetValue<int>();
    var (_, segunda) = await Inspecionar(imagem, "obra-geral");
    var depois = (await http.GetFromJsonNode("/saude"))!["chamadasAoModeloSimulado"]!.GetValue<int>();
    var ok = segunda?["deCache"]?.GetValue<bool>() == true && antes == depois && Id(primeira) == Id(segunda);
    return (ok, $"deCache={segunda?["deCache"]}, chamadas {antes} -> {depois}");
});

await Cenario("JPEG: dimensões lidas do cabeçalho", async () =>
{
    var (_, corpo) = await Inspecionar(Jpeg.Cabecalho(1280, 720), "obra-geral", "foto.jpg");
    var i = corpo?["inspecao"];
    return (i?["largura"]?.GetValue<int>() == 1280 && i?["altura"]?.GetValue<int>() == 720, $"{i?["largura"]} x {i?["altura"]}");
});

await Cenario("Arquivo que não é imagem (mesmo com nome .png): 415", async () =>
{
    var (status, _) = await Inspecionar(Encoding.UTF8.GetBytes("<script>alert(1)</script>"), "obra-geral", "foto.png");
    return (status == HttpStatusCode.UnsupportedMediaType, $"status {(int)status}");
});

await Cenario("Imagem pequena demais: 422", async () =>
{
    var (status, _) = await Inspecionar(Png.Criar("conforme", 100, 100), "obra-geral");
    return (status == HttpStatusCode.UnprocessableEntity, $"status {(int)status}");
});

await Cenario("PNG corrompido: 400", async () =>
{
    var (status, _) = await Inspecionar(Png.Criar("conforme")[..20], "obra-geral");
    return (status == HttpStatusCode.BadRequest, $"status {(int)status}");
});

await Cenario("Área que não existe: 400", async () =>
{
    var (status, corpo) = await Inspecionar(Png.Criar("conforme"), "telhado");
    return (status == HttpStatusCode.BadRequest && corpo?["detail"]?.ToString().Contains("obra-geral", StringComparison.Ordinal) == true, $"status {(int)status}");
});

await Cenario("Sem imagem: 400", async () =>
{
    var (status, _) = await Inspecionar(null, "obra-geral");
    return (status == HttpStatusCode.BadRequest, $"status {(int)status}");
});

await Cenario("Imagem anotada em SVG com as caixas e o motivo", async () =>
{
    var svg = await http.GetStringAsync($"/inspecoes/{idSemCapacete}/anotada.svg");
    var ok = svg.StartsWith("<svg", StringComparison.Ordinal) && svg.Contains("<rect", StringComparison.Ordinal)
        && svg.Contains("P2: sem capacete", StringComparison.Ordinal) && svg.Contains("data:image/png;base64,", StringComparison.Ordinal);
    return (ok, $"{svg.Length} caracteres");
});

await Cenario("Fila de revisão, decisão humana e métricas", async () =>
{
    var fila = (await http.GetFromJsonNode("/revisao"))!.AsArray();
    var naFila = fila.Any(i => i!["id"]!.GetValue<string>() == idBaixaConfianca);

    var r1 = await http.PostAsync($"/revisao/{idBaixaConfianca}", Json(new { decisao = "NaoConforme", revisor = "tec.seguranca", comentario = "Sem colete" }));
    // Auditoria por amostragem: o revisor discorda de um alerta do modelo
    var r2 = await http.PostAsync($"/revisao/{idSemCapacete}", Json(new { decisao = "Conforme", revisor = "tec.seguranca", comentario = "Capacete estava na mão, colocou em seguida" }));
    var invalida = await http.PostAsync($"/revisao/{idSemCapacete}", Json(new { decisao = "RevisaoHumana", revisor = "x" }));

    var filaDepois = (await http.GetFromJsonNode("/revisao"))!.AsArray();
    var m = (await http.GetFromJsonNode("/metricas"))!;
    var ok = naFila && r1.IsSuccessStatusCode && r2.IsSuccessStatusCode && invalida.StatusCode == HttpStatusCode.BadRequest
        && filaDepois.All(i => i!["id"]!.GetValue<string>() != idBaixaConfianca)
        && m["falsosAlarmes"]!.GetValue<int>() == 1 && m["revisadas"]!.GetValue<int>() == 2
        && m["tokensDeEntrada"]!.GetValue<long>() > 0;
    return (ok, $"revisadas={m["revisadas"]}, falsos alarmes={m["falsosAlarmes"]}, para revisão={m["percentualParaRevisao"]}%");
});

// Por último, porque consome a cota do minuto
await Cenario("Limite por minuto: excesso recebe 429", async () =>
{
    var imagem = Png.Criar("conforme", cor: 77);
    for (var i = 0; i < 80; i++)
    {
        var (status, _) = await Inspecionar(imagem, "obra-geral");
        if (status == HttpStatusCode.TooManyRequests) return (true, $"429 na requisição {i + 1} desta rodada");
    }
    return (false, "nunca recebeu 429");
});

// ---------- Resultado ----------

foreach (var (cenario, passou, detalhe) in resultados)
    Console.WriteLine($"{(passou ? "OK  " : "FALHOU")} {cenario}  [{detalhe}]");

var falhas = resultados.Count(r => !r.Passou);
Console.WriteLine();
Console.WriteLine($"{resultados.Count - falhas}/{resultados.Count} cenários passaram.");
return falhas == 0 ? 0 : 1;

static StringContent Json(object valor) => new(JsonSerializer.Serialize(valor), Encoding.UTF8, "application/json");

internal static class Extensoes
{
    public static async Task<JsonNode?> GetFromJsonNode(this HttpClient http, string url) =>
        JsonNode.Parse(await http.GetStringAsync(url));
}

/// <summary>Gera um PNG válido (cor sólida) com um chunk tEXt "cenario" para o modelo simulado.</summary>
internal static class Png
{
    public static byte[] Criar(string cenario, int largura = 640, int altura = 480, byte cor = 180)
    {
        using var saida = new MemoryStream();
        saida.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);

        var ihdr = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(ihdr, largura);
        BinaryPrimitives.WriteInt32BigEndian(ihdr.AsSpan(4), altura);
        ihdr[8] = 8; // 8 bits por canal
        ihdr[9] = 2; // RGB
        Chunk(saida, "IHDR", ihdr);
        Chunk(saida, "tEXt", Encoding.Latin1.GetBytes("cenario\0" + cenario));

        using var pixels = new MemoryStream();
        using (var z = new ZLibStream(pixels, CompressionLevel.Fastest, leaveOpen: true))
        {
            var linha = new byte[1 + largura * 3];
            for (var x = 0; x < largura; x++) { linha[1 + x * 3] = cor; linha[2 + x * 3] = (byte)(cor / 2); linha[3 + x * 3] = 40; }
            for (var y = 0; y < altura; y++) z.Write(linha);
        }
        Chunk(saida, "IDAT", pixels.ToArray());
        Chunk(saida, "IEND", []);
        return saida.ToArray();
    }

    private static void Chunk(Stream saida, string tipo, byte[] dados)
    {
        Span<byte> numero = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(numero, dados.Length);
        saida.Write(numero);
        var tipoEDados = Encoding.ASCII.GetBytes(tipo).Concat(dados).ToArray();
        saida.Write(tipoEDados);
        BinaryPrimitives.WriteUInt32BigEndian(numero, Crc32(tipoEDados));
        saida.Write(numero);
    }

    private static uint Crc32(byte[] dados)
    {
        var crc = 0xFFFFFFFFu;
        foreach (var b in dados)
        {
            crc ^= b;
            for (var k = 0; k < 8; k++) crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xEDB88320u : crc >> 1;
        }
        return ~crc;
    }
}

/// <summary>Só o cabeçalho de um JPEG (SOI, APP0 e SOF0): suficiente para testar a leitura das dimensões.</summary>
internal static class Jpeg
{
    public static byte[] Cabecalho(int largura, int altura)
    {
        var b = new List<byte> { 0xFF, 0xD8 };
        b.AddRange([0xFF, 0xE0, 0x00, 0x10, 0x4A, 0x46, 0x49, 0x46, 0x00, 0x01, 0x01, 0x00, 0x00, 0x01, 0x00, 0x01, 0x00, 0x00]);
        b.AddRange([0xFF, 0xC0, 0x00, 0x11, 0x08, (byte)(altura >> 8), (byte)altura, (byte)(largura >> 8), (byte)largura, 0x03,
            0x01, 0x22, 0x00, 0x02, 0x11, 0x01, 0x03, 0x11, 0x01]);
        b.AddRange([0xFF, 0xD9]);
        return [.. b];
    }
}
