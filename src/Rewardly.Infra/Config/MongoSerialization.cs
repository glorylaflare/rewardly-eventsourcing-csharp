using MongoDB.Bson;
using MongoDB.Bson.Serialization;
using MongoDB.Bson.Serialization.Conventions;
using MongoDB.Bson.Serialization.Serializers;

namespace Rewardly.Infra.Config;

/// <summary>
/// Configuração global de serialização do MongoDB. O driver 3.x não serializa Guid sem representação explícita
/// e rejeita o campo _id gerado automaticamente em documentos que não o declaram.
/// </summary>
public static class MongoSerialization
{
    private static readonly object Sync = new();
    private static bool _configured;

    public static void Configure()
    {
        lock (Sync)
        {
            if (_configured)
                return;

            BsonSerializer.TryRegisterSerializer(new GuidSerializer(GuidRepresentation.Standard));

            ConventionRegistry.Register(
                "Rewardly.IgnoreExtraElements",
                new ConventionPack { new IgnoreExtraElementsConvention(true) },
                _ => true);

            _configured = true;
        }
    }
}
