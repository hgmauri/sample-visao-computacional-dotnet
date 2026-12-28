using System.Buffers.Binary;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.AI;
using InspecaoEpi.Visao;

namespace InspecaoEpi.Infra;

/// <summary>
/// Modelo falso para rodar sem Azure e no CI. As imagens de teste são PNGs com um chunk de texto
/// "cenario"; o simulador lê esse chunk e devolve a resposta que um modelo multimodal daria.
/// Com Foundry:Endpoint preenchido, quem responde é o modelo de verdade.
/// </summary>
public sealed class ChatClientSimulado : IChatClient
{
    private static int _chamadas;

    public static int Chamadas => Volatile.Read(ref _chamadas);

    public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
    {
        Interlocked.Increment(ref _chamadas);
        var usuario = messages.Last(m => m.Role == ChatRole.User);
        var imagem = usuario.Contents.OfType<DataContent>().Single();
        var prompt = string.Concat(usuario.Contents.OfType<TextContent>().Select(t => t.Text));
        var cenario = LerCenario(imagem.Data.Span) ?? "conforme";

        var texto = cenario == "json-invalido"
            ? "Desculpe, não consigo ajudar com isso."
            : JsonSerializer.Serialize(Resposta(cenario, imagem, prompt), InspetorVisual.Json);

        return Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, texto))
        {
            Usage = new UsageDetails { InputTokenCount = 1200, OutputTokenCount = 180 },
        });
    }

    private static ResultadoDoModelo Resposta(string cenario, DataContent imagem, string prompt)
    {
        const StatusDoEpi S = StatusDoEpi.Presente, N = StatusDoEpi.Ausente, V = StatusDoEpi.NaoVisivel;
        static PessoaDetectada P(int n, int x, StatusDoEpi capacete, StatusDoEpi colete, StatusDoEpi oculos, StatusDoEpi luvas) =>
            new(n, new Caixa(x, 60, 180, 380), capacete, colete, oculos, luvas);

        return cenario switch
        {
            "sem-capacete" => new(QualidadeDaImagem.Boa, null, [P(1, 60, S, S, S, S), P(2, 380, N, S, S, S)], 0.91, "Duas pessoas na laje."),
            "sem-oculos" => new(QualidadeDaImagem.Boa, null, [P(1, 200, S, S, N, S)], 0.88, "Uma pessoa operando esmerilhadeira."),
            "baixa-confianca" => new(QualidadeDaImagem.Boa, null, [P(1, 200, S, N, S, S)], 0.52, "Pessoa distante da câmera."),
            "escura" => new(QualidadeDaImagem.Escura, "Pouca luz, pessoas sem contorno definido", [], 0.3, null),
            "de-costas" => new(QualidadeDaImagem.Boa, null, [P(1, 200, S, S, V, V)], 0.86, "Pessoa de costas para a câmera."),
            "sem-pessoas" => new(QualidadeDaImagem.Boa, null, [], 0.95, "Área vazia."),
            "caixa-fora" => new(QualidadeDaImagem.Boa, null, [P(1, 500, S, S, S, S) with { Caixa = new Caixa(500, 300, 900, 900) }, P(2, 5000, S, S, S, S)], 1.4, null),
            "eco" => new(QualidadeDaImagem.Boa, null, [], 0.99,
                $"detail={imagem.AdditionalProperties?["detail"]}; mediaType={imagem.MediaType}; prompt={prompt}"),
            _ => new(QualidadeDaImagem.Boa, null, [P(1, 60, S, S, S, S), P(2, 380, S, S, S, S)], 0.93, "Duas pessoas na laje."),
        };
    }

    /// <summary>Procura um chunk tEXt com a chave "cenario" no PNG.</summary>
    private static string? LerCenario(ReadOnlySpan<byte> png)
    {
        var i = 8;
        while (i + 12 <= png.Length)
        {
            var tamanho = (int)BinaryPrimitives.ReadUInt32BigEndian(png.Slice(i, 4));
            if (tamanho < 0 || i + 12 + tamanho > png.Length) return null;
            if (png.Slice(i + 4, 4).SequenceEqual("tEXt"u8))
            {
                var dados = Encoding.Latin1.GetString(png.Slice(i + 8, tamanho));
                var partes = dados.Split('\0', 2);
                if (partes is ["cenario", var valor]) return valor;
            }
            i += 12 + tamanho;
        }
        return null;
    }

    public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException("A inspeção não usa streaming.");

    public object? GetService(Type serviceType, object? serviceKey = null) => serviceType.IsInstanceOfType(this) ? this : null;

    public void Dispose() { }
}
