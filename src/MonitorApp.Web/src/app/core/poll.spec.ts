import { Observable, of, throwError } from 'rxjs';
import { poll } from './poll';

describe('poll', () => {
  beforeEach(() => vi.useFakeTimers());
  afterEach(() => vi.useRealTimers());

  it('keeps polling after a failed request and reports the error', () => {
    const results: number[] = [];
    const errors: unknown[] = [];
    let call = 0;
    const source = (): Observable<number> => (++call === 1 ? throwError(() => new Error('502')) : of(call));

    const sub = poll(source, 30_000, e => errors.push(e)).subscribe(v => results.push(v));
    vi.advanceTimersByTime(0); // primer tick inmediato
    expect(errors.length).toBe(1);
    expect(results).toEqual([]);

    vi.advanceTimersByTime(30_000);
    expect(results).toEqual([2]);

    vi.advanceTimersByTime(30_000);
    expect(results).toEqual([2, 3]);
    sub.unsubscribe();
  });
});
