const scripts = [/\p{Script=Latin}/u, /\p{Script=Cyrillic}/u, /\p{Script=Greek}/u, /\p{Script=Armenian}/u, /\p{Script=Han}|\p{Script=Hiragana}|\p{Script=Katakana}|\p{Script=Hangul}/u, /\p{Script=Arabic}/u, /\p{Script=Hebrew}/u, /\p{Script=Thai}/u];

/** A label with letters of two alphabets ("аpple.com" with a Cyrillic а) can pass for another name: adding such a domain is confirmed first. */
export const mixesScripts = (domain: string): boolean =>
  domain.normalize('NFC').split('.').some((label) => scripts.filter((s) => s.test(label)).length > 1);
