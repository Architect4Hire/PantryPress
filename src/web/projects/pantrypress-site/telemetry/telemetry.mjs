// OpenTelemetry for the public site's SSR server (PP7.2a), loaded with `node --import` ahead of server.mjs, so the
// instrumentation is in place before the server listens. It does nothing unless an OTLP endpoint is configured: Aspire
// sets one locally, with the protocol and the batch delay; PP19.2 decides the deployed one.
//
// Traces go through the privacy step first and carry only this server's own context (reader-privacy.mjs). Metrics and
// the SDK's own settings come from the standard OTEL_* variables.

import { OTLPTraceExporter as GrpcTraceExporter } from '@opentelemetry/exporter-trace-otlp-grpc';
import { OTLPTraceExporter as ProtobufTraceExporter } from '@opentelemetry/exporter-trace-otlp-proto';
import { startNodeSdk } from '@opentelemetry/sdk-node';
import { BatchSpanProcessor } from '@opentelemetry/sdk-trace';
import { instrumentations, propagators, spanProcessors } from './reader-privacy.mjs';

const env = process.env;

// A declarative configuration file replaces everything given here - the privacy step and the propagators included - and
// may turn on header capture, so the server refuses to start rather than send a reader's details.
if (env.OTEL_CONFIG_FILE) {
  console.error(
    'OTEL_CONFIG_FILE is set, which would bypass the reader-privacy step. Unset it and configure telemetry with OTEL_* variables.',
  );
  process.exit(1);
}

if (env.OTEL_EXPORTER_OTLP_ENDPOINT || env.OTEL_EXPORTER_OTLP_TRACES_ENDPOINT) {
  const protocol =
    env.OTEL_EXPORTER_OTLP_TRACES_PROTOCOL ?? env.OTEL_EXPORTER_OTLP_PROTOCOL ?? 'http/protobuf';
  const exporter = protocol === 'grpc' ? new GrpcTraceExporter() : new ProtobufTraceExporter();
  const delay = Number.parseInt(env.OTEL_BSP_SCHEDULE_DELAY ?? '', 10);

  const sdk = startNodeSdk({
    spanProcessors: spanProcessors(
      new BatchSpanProcessor({
        exporter,
        scheduledDelayMillis: Number.isFinite(delay) && delay >= 0 ? delay : undefined,
      }),
    ),
    propagators: propagators(),
    instrumentations: instrumentations(),
  });

  // What is still queued is sent before the process goes; the server itself keeps no other state to save.
  const stop = () => {
    sdk.shutdown().finally(() => process.exit(0));
  };
  process.once('SIGTERM', stop);
  process.once('SIGINT', stop);
}
