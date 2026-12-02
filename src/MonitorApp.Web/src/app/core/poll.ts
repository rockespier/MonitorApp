import { EMPTY, Observable, catchError, switchMap, timer } from 'rxjs';

/**
 * Ejecuta `source` ahora y cada `intervalMs`. Un error (reinicio del servidor, 502 de IIS, corte de red)
 * se reporta con `onError` y NO corta el sondeo: el siguiente intento vuelve a probar.
 */
export function poll<T>(source: () => Observable<T>, intervalMs: number, onError: (err: unknown) => void): Observable<T> {
  return timer(0, intervalMs).pipe(
    switchMap(() =>
      source().pipe(
        catchError(err => {
          onError(err);
          return EMPTY;
        }),
      ),
    ),
  );
}
