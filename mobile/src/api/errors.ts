import type { ProblemDetails } from './types';

// The server answered with an error status (body: ProblemDetails).
export class ApiError extends Error {
  constructor(
    readonly status: number,
    readonly problem: ProblemDetails,
    readonly traceId: string | null,
    readonly retryAfterSeconds: number | null,
  ) {
    super(problem.title ?? `Request failed (${status})`);
    this.name = 'ApiError';
  }

  static async fromResponse(response: Response): Promise<ApiError> {
    let problem: ProblemDetails = {};
    try {
      problem = (await response.json()) as ProblemDetails;
    } catch {
      // not JSON: keep the status only
    }
    const retryAfter = Number(response.headers.get('Retry-After'));
    return new ApiError(
      response.status,
      problem,
      response.headers.get('X-Trace-Id'),
      Number.isFinite(retryAfter) && retryAfter > 0 ? retryAfter : null,
    );
  }
}

// The server could not be reached (no network, wrong address, timeout). Tokens are kept.
export class NetworkError extends Error {
  constructor(message: string) {
    super(message);
    this.name = 'NetworkError';
  }
}

// The refresh token was rejected: the user has to sign in again.
export class SessionExpiredError extends Error {
  constructor() {
    super('Your session has ended. Please sign in again.');
    this.name = 'SessionExpiredError';
  }
}
