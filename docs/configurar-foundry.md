# Configurar o Microsoft Foundry

## 1. Recurso e deployment

1. No portal do [Microsoft Foundry](https://ai.azure.com), crie um projeto (ou use um existente).
2. Em **Modelos**, faça o deployment de um modelo com entrada de imagem. O exemplo usa `gpt-5.4-mini`.
3. Anote o endpoint do recurso, no formato `https://SEU-RECURSO.services.ai.azure.com/`.

Confira a disponibilidade por região antes de escolher. Se os dados precisam ficar no Brasil, verifique se o modelo está disponível em deployment regional na região desejada.

## 2. Acesso sem chave

O exemplo autentica com `DefaultAzureCredential` (Entra ID). Dê à sua conta, e depois à Managed Identity da aplicação, o papel **Azure AI User** no recurso do Foundry.

```bash
az login
```

## 3. Configurar a API

```bash
cd src/InspecaoEpi
dotnet user-secrets init
dotnet user-secrets set Foundry:Endpoint https://SEU-RECURSO.services.ai.azure.com/
dotnet user-secrets set Foundry:Deployment gpt-5.4-mini
dotnet run
```

`GET /saude` deve responder `"modelo": "foundry"`.

## 4. Ajustes que mudam custo e qualidade

| Configuração | Padrão | Efeito |
|--------------|--------|--------|
| `Visao:Detalhe` | `high` | `low` reduz tokens e latência, mas perde EPI pequeno (óculos, luvas) em pessoas distantes |
| `Visao:LimiarDeConfianca` | `0.75` | Mais alto manda mais casos para revisão humana |
| `Visao:CacheEmMinutos` | `10` | Evita pagar de novo pela mesma foto |
| `Visao:InspecoesPorMinuto` | `60` | Teto de custo por minuto |
| `Visao:RetencaoDaImagemEmHoras` | `24` | Depois disso só o resultado fica |
| `Regras:Areas` | 3 áreas | EPI exigido por área |

## 5. Antes de produção

- Rode um lote de fotos reais da obra, revise todas e acompanhe `GET /metricas`. Ajuste prompt, `Detalhe` e limiar com esses números, não com impressão.
- Troque a `Seguranca:ApiKey` falsa por um segredo do Key Vault e coloque a API atrás de um gateway.
- Troque o repositório em memória por banco e Blob Storage.
