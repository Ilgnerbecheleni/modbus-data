import type { BridgeError, BridgeEvent, BridgeResponse, RequestMap } from './contracts';

interface WebView {
  postMessage(message: unknown): void;
  addEventListener(type: 'message', listener: (event: MessageEvent) => void): void;
}
declare global {
  interface Window {
    chrome?: { webview?: WebView };
  }
}

const TIMEOUT_MS = 45_000;
/** Dependem de uma janela aberta para o usuário ou do tamanho do período: não há prazo certo. */
const NO_TIMEOUT = new Set<keyof RequestMap>(['db.pickSqliteFile', 'history.query', 'history.list', 'history.export']);
const webview = window.chrome?.webview;
const pending = new Map<string, (response: BridgeResponse) => void>();
const listeners = new Set<(event: BridgeEvent) => void>();

/** Falso quando a página é aberta em um navegador comum, fora do programa. */
export const isHosted = webview !== undefined;

export class BridgeFailure extends Error {
  constructor(readonly error: BridgeError) {
    super(error.message);
  }
}

webview?.addEventListener('message', ({ data }: MessageEvent<BridgeResponse | BridgeEvent>) => {
  if (data.kind === 'event') {
    listeners.forEach((listener) => listener(data));
    return;
  }
  pending.get(data.id)?.(data);
  pending.delete(data.id);
});

export function onEvent(listener: (event: BridgeEvent) => void) {
  listeners.add(listener);
}

/** Envia um pedido ao C# e espera a resposta com o mesmo id. */
export function request<K extends keyof RequestMap>(type: K, payload: RequestMap[K]['payload']): Promise<RequestMap[K]['result']> {
  return new Promise((resolve, reject) => {
    const id = crypto.randomUUID();
    const timer = NO_TIMEOUT.has(type) ? undefined : setTimeout(() => {
      pending.delete(id);
      reject(new BridgeFailure({ code: 'internal', message: 'O programa não respondeu a tempo.', fields: null }));
    }, TIMEOUT_MS);
    pending.set(id, (response) => {
      clearTimeout(timer);
      if (response.ok) resolve(response.payload as RequestMap[K]['result']);
      else reject(new BridgeFailure(response.error));
    });
    webview?.postMessage({ id, type, payload });
  });
}
