// What the SSR server's telemetry may say about a request (PP7.2a; PSEC-005). A reader's address, their browser's
// description of itself, and whatever they put in an address's query string are personal or untrusted, so none of them
// leaves this process: the attributes that carry them are removed from every span and its events before any exporter sees
// it, and a query is cut from every recorded URL - the reader's own and, from PP7.13, the page-data call's. No header is
// captured, and the instrumentation's own `server.address` is removed too, because it reads a client's `Forwarded` and
// `X-Forwarded-Host` before `Host`, so a reader could make a trace name another blog. What a span keeps is the method, the
// path, the status, and the timing.
//
// Context is the server's own: a reader's `traceparent` and `baggage` are never believed, so a reader can neither join
// nor steer a trace, and the server sends only its own trace context onward - never baggage, which would carry a
// client's words to the Site beside the reader's host (PP7.13).
//
// Kept apart from telemetry.mjs, which starts the SDK when it is imported, so a test can build the same pieces.

import { ROOT_CONTEXT } from '@opentelemetry/api';
import { W3CTraceContextPropagator } from '@opentelemetry/core';
import { HttpInstrumentation } from '@opentelemetry/instrumentation-http';
import { UndiciInstrumentation } from '@opentelemetry/instrumentation-undici';

/** The server's health route (PP7.2a), mapped in Development only and never traced. */
export const HEALTH_PATH = '/_pp/health';

/** Attributes removed outright, in today's semantic conventions and the older ones. */
export const READER_ATTRIBUTES = Object.freeze([
  // The reader's address, whether from the socket or a forwarding header.
  'client.address',
  'client.port',
  'network.peer.address',
  'network.peer.port',
  'http.client_ip',
  'net.peer.ip',
  'net.peer.port',
  'net.sock.peer.addr',
  'net.sock.peer.port',
  // What they typed after the path.
  'url.query',
  // What their browser says about itself.
  'user_agent.original',
  'http.user_agent',
  // The host as a client claims it, forwarding headers first.
  'server.address',
  'server.port',
  'http.host',
  'net.host.name',
  'net.host.port',
]);

/** Prefixes of attributes that hold a header's value, should any instrumentation ever be told to capture one. */
export const HEADER_PREFIXES = Object.freeze(['http.request.header.', 'http.response.header.']);

/** Attributes holding a URL or a request target, recorded without its query or fragment. */
export const URL_ATTRIBUTES = Object.freeze(['url.full', 'http.url', 'http.target']);

/** Free text an error event carries, which may quote an address: any query or fragment in it is cut. */
export const TEXT_ATTRIBUTES = Object.freeze(['exception.message', 'exception.stacktrace']);

const queryInText = /(https?:\/\/[^\s?#'"]*)[?#][^\s'"]*/g;

/** Removes a reader's details from a set of attributes, in place. */
export function removeReaderDetails(attributes) {
  if (!attributes) {
    return;
  }

  for (const key of Object.keys(attributes)) {
    if (
      READER_ATTRIBUTES.includes(key) ||
      HEADER_PREFIXES.some((prefix) => key.startsWith(prefix))
    ) {
      delete attributes[key];
    }
  }

  for (const key of URL_ATTRIBUTES) {
    const value = attributes[key];
    if (typeof value === 'string') {
      const end = value.search(/[?#]/);
      if (end >= 0) {
        attributes[key] = value.slice(0, end);
      }
    }
  }

  for (const key of TEXT_ATTRIBUTES) {
    const value = attributes[key];
    if (typeof value === 'string') {
      attributes[key] = value.replace(queryInText, '$1');
    }
  }
}

/**
 * Runs first among the span processors. The SDK's spans keep their attributes in a plain object that a processor may
 * change before the span is exported; the HTTP instrumentation sets most of them when the span starts and some only as
 * it ends, so both moments are covered, and the events with the last. `onEnding` is marked experimental by the SDK:
 * without it the test of this module fails, rather than a reader's details being sent.
 */
export class ReaderPrivacySpanProcessor {
  onStart(span) {
    removeReaderDetails(span.attributes);
  }

  onEnding(span) {
    removeReaderDetails(span.attributes);
    for (const event of span.events ?? []) {
      removeReaderDetails(event.attributes);
    }
  }

  onEnd() {}

  forceFlush() {
    return Promise.resolve();
  }

  shutdown() {
    return Promise.resolve();
  }
}

/** The span processors, in order: the privacy step, then the one that exports. Both telemetry.mjs and its test use it. */
export function spanProcessors(exporting) {
  return [new ReaderPrivacySpanProcessor(), exporting];
}

/**
 * Believes nothing a client sends and sends W3C trace context alone: every trace starts at this server, and no baggage
 * travels on.
 */
export class OwnTraceContextPropagator {
  #traceContext = new W3CTraceContextPropagator();

  inject(context, carrier, setter) {
    this.#traceContext.inject(context, carrier, setter);
  }

  extract() {
    return ROOT_CONTEXT;
  }

  fields() {
    return this.#traceContext.fields();
  }
}

/** The propagators, for telemetry.mjs and its test alike. */
export function propagators() {
  return [new OwnTraceContextPropagator()];
}

/**
 * Whether an incoming request is the health probe, which is not traced. The exact path, and only where the route exists,
 * so no reader's page can pass as it (`/_pp/../pie` is not the probe).
 */
export function isHealthProbe(request, environment = process.env) {
  if (environment.NODE_ENV !== 'development' || typeof request.url !== 'string') {
    return false;
  }

  const path = request.url.split('?', 1)[0];
  return path === HEALTH_PATH;
}

/** Incoming requests and outgoing `fetch` calls; nothing else is instrumented. */
export function instrumentations() {
  return [
    new HttpInstrumentation({ ignoreIncomingRequestHook: (request) => isHealthProbe(request) }),
    new UndiciInstrumentation(),
  ];
}
