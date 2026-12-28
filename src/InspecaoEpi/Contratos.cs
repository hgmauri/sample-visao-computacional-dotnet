using InspecaoEpi.Regras;

namespace InspecaoEpi;

public sealed record PedidoDeRevisao(Decisao Decisao, string Revisor, string? Comentario);
