using System.Collections.Concurrent;
using Microsoft.Extensions.Options;
using InspecaoEpi.Regras;
using InspecaoEpi.Visao;

namespace InspecaoEpi.Inspecoes;

public sealed record RevisaoHumana(Decisao Decisao, string Revisor, string? Comentario, DateTimeOffset Em);

public sealed record Inspecao(
    Guid Id,
    string Area,
    string? Camera,
    DateTimeOffset Em,
    string Sha256,
    int Largura,
    int Altura,
    Decisao Decisao,
    IReadOnlyList<string> Motivos,
    ResultadoDoModelo? Resultado,
    long? TokensDeEntrada,
    long? TokensDeSaida,
    double DuracaoEmMs,
    RevisaoHumana? Revisao = null);

/// <summary>
/// Em memória para o exemplo. Em produção: banco para o resultado e Blob Storage com
/// política de ciclo de vida para a imagem. A imagem fica guardada só pelo tempo da retenção.
/// </summary>
public sealed class RepositorioDeInspecoes(IOptions<OpcoesDeVisao> opcoes, TimeProvider relogio)
{
    private readonly ConcurrentDictionary<Guid, Inspecao> _inspecoes = new();
    private readonly ConcurrentDictionary<Guid, (byte[] Bytes, string MediaType, DateTimeOffset Em)> _imagens = new();
    private readonly ConcurrentDictionary<(string Sha, string Area), Guid> _porHash = new();

    public void Salvar(Inspecao inspecao, byte[] imagem, string mediaType)
    {
        ApagarImagensVencidas();
        _inspecoes[inspecao.Id] = inspecao;
        _imagens[inspecao.Id] = (imagem, mediaType, inspecao.Em);
        _porHash[(inspecao.Sha256, inspecao.Area.ToLowerInvariant())] = inspecao.Id;
    }

    /// <summary>Mesma foto, mesma área, dentro da janela: devolve a análise anterior sem chamar o modelo.</summary>
    public Inspecao? BuscarRecente(string sha, string area)
    {
        if (!_porHash.TryGetValue((sha, area.ToLowerInvariant()), out var id) || !_inspecoes.TryGetValue(id, out var inspecao))
            return null;
        return relogio.GetUtcNow() - inspecao.Em <= TimeSpan.FromMinutes(opcoes.Value.CacheEmMinutos) ? inspecao : null;
    }

    public Inspecao? Buscar(Guid id) => _inspecoes.GetValueOrDefault(id);

    public (byte[] Bytes, string MediaType)? Imagem(Guid id)
    {
        ApagarImagensVencidas();
        return _imagens.TryGetValue(id, out var img) ? (img.Bytes, img.MediaType) : null;
    }

    public IReadOnlyList<Inspecao> Todas() => [.. _inspecoes.Values.OrderByDescending(i => i.Em)];

    public Inspecao? Revisar(Guid id, RevisaoHumana revisao)
    {
        while (_inspecoes.TryGetValue(id, out var atual))
        {
            if (_inspecoes.TryUpdate(id, atual with { Revisao = revisao }, atual))
                return _inspecoes[id];
        }
        return null;
    }

    private void ApagarImagensVencidas()
    {
        var limite = relogio.GetUtcNow() - TimeSpan.FromHours(opcoes.Value.RetencaoDaImagemEmHoras);
        foreach (var (id, img) in _imagens)
        {
            if (img.Em < limite) _imagens.TryRemove(id, out _);
        }
    }
}
