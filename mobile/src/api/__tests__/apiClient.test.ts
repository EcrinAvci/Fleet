import { createApiClient } from '../apiClient';
import { ApiError, NetworkError } from '../errors';
import { fakeResponse } from '../../test/fakes';

const session = {
  getAccessToken: async () => 'access-1',
  refreshAfterUnauthorized: async () => 'access-2',
  endSession: async (): Promise<never> => {
    throw new Error('ended');
  },
};

describe('apiClient', () => {
  it('sends the bearer token and parses JSON', async () => {
    const fetchFn = jest.fn(async () => fakeResponse(200, [{ id: 'v1' }]));
    const api = createApiClient({
      session,
      getBaseUrl: () => 'http://h:8080',
      fetchFn,
    });

    const result = await api.get<{ id: string }[]>('/api/vehicles');

    expect(result).toEqual([{ id: 'v1' }]);
    expect(fetchFn).toHaveBeenCalledWith(
      'http://h:8080/api/vehicles',
      expect.objectContaining({
        headers: expect.objectContaining({ Authorization: 'Bearer access-1' }),
      }),
    );
  });

  it('turns ProblemDetails into an ApiError with the trace id and Retry-After', async () => {
    const fetchFn = async () =>
      fakeResponse(
        429,
        { title: 'Too many login attempts. Try again later.', status: 429 },
        { 'X-Trace-Id': 'abc123', 'Retry-After': '42' },
      );
    const api = createApiClient({
      session,
      getBaseUrl: () => 'http://h',
      fetchFn,
    });

    const error = (await api.get('/api/x').catch(e => e)) as ApiError;

    expect(error).toBeInstanceOf(ApiError);
    expect(error.status).toBe(429);
    expect(error.message).toBe('Too many login attempts. Try again later.');
    expect(error.traceId).toBe('abc123');
    expect(error.retryAfterSeconds).toBe(42);
  });

  it('reports transport failures as NetworkError', async () => {
    const fetchFn = async (): Promise<Response> => {
      throw new TypeError('Network request failed');
    };
    const api = createApiClient({
      session,
      getBaseUrl: () => 'http://h',
      fetchFn,
    });

    await expect(api.get('/api/x')).rejects.toBeInstanceOf(NetworkError);
  });
});
