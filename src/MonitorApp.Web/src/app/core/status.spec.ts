import { formatDuration, formatUptime, statusColor } from './status';

describe('status helpers', () => {
  it('maps status to color class', () => {
    expect(statusColor('Up')).toBe('up');
    expect(statusColor('Down')).toBe('down');
    expect(statusColor('Paused')).toBe('paused');
    expect(statusColor('Pending')).toBe('pending');
  });

  it('formats durations like Telegram alerts', () => {
    expect(formatDuration(45)).toBe('45s');
    expect(formatDuration(200)).toBe('3m 20s');
    expect(formatDuration(65 * 60)).toBe('1h 05m');
    expect(formatDuration(52 * 3600)).toBe('2d 4h');
  });

  it('formats uptime with two decimals', () => {
    expect(formatUptime(99.95)).toBe('99.95%');
    expect(formatUptime(100)).toBe('100.00%');
  });
});
