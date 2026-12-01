using Xunit;

namespace Ryzhuk.Assistant.Tests;

/// <summary>
/// Collezione xUnit condivisa dai test che mutano la variabile d'ambiente di
/// processo <c>RYZHUK_OS_ADAPTER_URL</c> (EnvVarGuard in
/// MemoryEndpointsIntegrationTests, ModelRoutingAndContextBuildIntegrationTests,
/// RyzhukOsGraphIntegrationTests). xUnit esegue in parallelo le classi di test per
/// default, ma la variabile d'ambiente e' globale al processo: senza questa
/// collezione, due classi che la impostano nello stesso momento si "rubano" a
/// vicenda l'URL del Ryzhuk OS Adapter finto, causando fallimenti intermittenti
/// (route/context/memoria che vedono Ryzhuk OS raggiungibile o irraggiungibile a
/// seconda di quale test ha vinto la corsa - emerso eseguendo la suite completa su
/// Windows dopo la correzione T-016/A del token peer). Le tre classi si dichiarano
/// in questa collezione: xUnit le esegue quindi in sequenza FRA LORO, restando
/// parallele rispetto a tutte le altre classi di test.
/// Nota: volutamente SENZA DisableParallelization (in xUnit v2 renderebbe la
/// collezione una coda esclusiva eseguita da sola dopo tutto il resto, ~200 s su
/// ~300 s di suite). E' sicuro perche' <c>RyzhukOsAdapterClient</c> legge l'URL dalla
/// variabile d'ambiente solo dopo aver trovato un token peer, e solo le classi di
/// questa collezione ne creano uno.
/// </summary>
[CollectionDefinition("RyzhukOsAdapterEnv")]
public sealed class RyzhukOsAdapterEnvCollection;
