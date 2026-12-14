import { DurationPipe } from './duration.pipe';

describe('DurationPipe', () => {
  const pipe = new DurationPipe();

  it('formats milliseconds across ms, s, min, hr, d and handles empty values', () => {
    expect(pipe.transform(null)).toBe('—');
    expect(pipe.transform(undefined)).toBe('—');
    expect(pipe.transform(250)).toBe('250 ms');
    expect(pipe.transform(5400)).toBe('5.4 s');
    expect(pipe.transform(150_000)).toBe('2.5 min');
    expect(pipe.transform(7_200_000)).toBe('2.0 hr');
    expect(pipe.transform(172_800_000)).toBe('2.0 d');
  });
});
