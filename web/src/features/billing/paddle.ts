// Paddle.js, loaded from Paddle only when a checkout is about to open, so no other page
// runs third-party code. These are just the parts of it that we use.
type PaddleJs = {
  Environment: { set: (environment: "sandbox") => void };
  Initialize: (options: {
    token: string;
    eventCallback: (event: { name?: string }) => void;
  }) => void;
  Checkout: { open: (options: { transactionId: string }) => void };
};

declare global {
  interface Window {
    Paddle?: PaddleJs;
  }
}

const SCRIPT_URL = "https://cdn.paddle.com/paddle/v2/paddle.js";
const unavailable = () =>
  new Error(
    "Couldn't load the checkout. Check your connection or ad blocker, then try again.",
  );

/** A client-side token is made to be public. Sandbox tokens start with "test_". */
export const paddleToken: string | undefined =
  import.meta.env.VITE_PADDLE_CLIENT_TOKEN || undefined;

let loading: Promise<PaddleJs> | null = null;
let onCompleted: (() => void) | null = null;

function loadScript() {
  return new Promise<PaddleJs>((resolve, reject) => {
    const script = document.createElement("script");
    script.src = SCRIPT_URL;
    script.onload = () =>
      window.Paddle ? resolve(window.Paddle) : reject(unavailable());
    script.onerror = () => {
      script.remove();
      reject(unavailable());
    };
    document.head.append(script);
  });
}

/**
 * Loads and sets up Paddle.js once. If the address has ?_ptxn=, as Paddle's payment
 * links do, setting it up opens that checkout by itself.
 */
export function preparePaddle(completed: () => void) {
  onCompleted = completed;
  const token = paddleToken;
  if (!token) return Promise.reject(new Error("Checkout isn't set up."));

  loading ??= loadScript()
    .then((paddle) => {
      if (token.startsWith("test_")) paddle.Environment.set("sandbox");
      paddle.Initialize({
        token,
        eventCallback: (event) => {
          if (event.name === "checkout.completed") onCompleted?.();
        },
      });
      return paddle;
    })
    .catch((error: unknown) => {
      // Let the next try load it again.
      loading = null;
      throw error;
    });

  return loading;
}
