import { parseCharacter, type DDOBuildImport, type ParseOptions } from './ddoBuildModel';
export type { DDOBuildImport, ParseOptions } from './ddoBuildModel';

const xmlParser = new DOMParser();
function parseXml(xmlText: string): Document {
  // Strip UTF-8 BOM and normalize line endings to LF so parsed text is
  // platform-independent (Windows checkouts use CRLF, CI uses LF).
  const stripped = xmlText.charCodeAt(0) === 0xFEFF ? xmlText.slice(1) : xmlText;
  return xmlParser.parseFromString(stripped.replace(/\r\n?/g, '\n'), 'application/xml');
}

export function parseDDOBuildFile(xmlText: string, options?: ParseOptions): DDOBuildImport | null {
  const doc = parseXml(xmlText);
  if (doc.querySelector('parsererror')) return null;

  const character = doc.querySelector('Character');
  if (!character) return null;

  return parseCharacter(character, options);
}

/** Says why parseDDOBuildFile returned null for this text. */
export function explainBuildFileError(xmlText: string): string {
  if (!xmlText.trim()) return 'The file is empty.';
  const doc = parseXml(xmlText);
  const error = doc.querySelector('parsererror');
  if (error) {
    // Browsers wrap the useful part in their own headings.
    const text = (error.textContent ?? '').replace(/\s+/g, ' ');
    const detail = /error on line .*?(?= Below is|Below is|$)/i.exec(text)?.[0].replace(/^e/, 'E') ?? text;
    return `The file is damaged or is not a .DDOBuild file. ${detail.slice(0, 300)}`.trim();
  }
  const character = doc.querySelector('Character');
  if (!character) return 'This file has no character in it, so it is not a .DDOBuild file.';
  if (!character.querySelector('Life')) return 'The character in this file has no lives. Add a life in DDOBuilder, save, then import again.';
  return 'The life selected in this file has no builds. Add a build to it in DDOBuilder, or select another life, save, then import again.';
}
