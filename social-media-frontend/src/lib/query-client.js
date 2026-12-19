import { QueryClient } from "@tanstack/react-query";

/**
 * Creates the React Query client. Queries are not retried on 4xx (validation, 404 tenant miss, 401 handled by
 * the axios refresh interceptor); network/5xx get one retry.
 */
export function createQueryClient() {
  return new QueryClient({
    defaultOptions: {
      queries: {
        staleTime: 30_000,
        refetchOnWindowFocus: false,
        retry: (count, error) => count < 1 && !(error?.status >= 400 && error?.status < 500),
      },
      mutations: { retry: false },
    },
  });
}
