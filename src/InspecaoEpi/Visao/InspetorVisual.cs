using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;
using InspecaoEpi.Imagens;

namespace InspecaoEpi.Visao;

public sealed record AnaliseVisual(
    ResultadoDoModelo? Resultado,
    string? Falha,
    long? TokensDeEntrada,
    long? TokensDeSaida,
    TimeSpan Duracao);

/// <summary>
/// Manda a foto para o modelo multimodal do Microsoft Foundry e exige a resposta no formato
/// de <see cref="ResultadoDoModelo"/>. Não decide nada: quem decide é <c>RegrasDeEpi</c>.
/// </summary>
public sealed partial class InspetorVisual(IChatClient chat, IOptions<OpcoesDeVisao> opcoes, ILogger<InspetorVisual> logger)
{
    public static readonly JsonSerializerOptions Json = CriarJson();

    public async Task<AnaliseVisual> AnalisarAsync(ImagemRecebida imagem, string area, CancellationToken ct)
    {
        var imagemParaOModelo = new DataContent(imagem.Bytes, imagem.MediaType)
        {
            // Lido pelo Microsoft.Extensions.AI.OpenAI e enviado como "detail" do image_url
            AdditionalProperties = new() { ["detail"] = opcoes.Value.Detalhe },
        };

        List<ChatMessage> mensagens =
        [
            new(ChatRole.System, PromptDeInspecao.Sistema),
            new(ChatRole.User, [new TextContent(PromptDeInspecao.Usuario(imagem.Largura, imagem.Altura, area)), imagemParaOModelo]),
        ];

        using var limite = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limite.CancelAfter(TimeSpan.FromSeconds(opcoes.Value.TimeoutDoModeloEmSegundos));
        var relogio = Stopwatch.StartNew();

        try
        {
            // Sem Temperature/TopP: modelos de raciocínio (gpt-5.x) rejeitam esses parâmetros.
            var resposta = await chat.GetResponseAsync<ResultadoDoModelo>(
                mensagens, Json, new ChatOptions(), useJsonSchemaResponseFormat: true, limite.Token);

            var uso = resposta.Usage;
            if (resposta.TryGetResult(out var resultado) && resultado is not null)
                return new(resultado, null, uso?.InputTokenCount, uso?.OutputTokenCount, relogio.Elapsed);

            LogRespostaInvalida(logger, imagem.Sha256[..12]);
            return new(null, "A resposta do modelo veio fora do formato esperado.", uso?.InputTokenCount, uso?.OutputTokenCount, relogio.Elapsed);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return new(null, "O modelo não respondeu a tempo.", null, null, relogio.Elapsed);
        }
        catch (JsonException)
        {
            LogRespostaInvalida(logger, imagem.Sha256[..12]);
            return new(null, "A resposta do modelo veio fora do formato esperado.", null, null, relogio.Elapsed);
        }
    }

    private static JsonSerializerOptions CriarJson()
    {
        var json = new JsonSerializerOptions(JsonSerializerDefaults.Web)
        {
            TypeInfoResolver = new DefaultJsonTypeInfoResolver(),
        };
        json.Converters.Add(new JsonStringEnumConverter());
        json.MakeReadOnly();
        return json;
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Resposta do modelo fora do formato para a imagem {Hash}")]
    private static partial void LogRespostaInvalida(ILogger logger, string hash);
}
