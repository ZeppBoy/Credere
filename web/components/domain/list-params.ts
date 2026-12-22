import { PAGE_SIZE } from "@/lib/api";

type RawSearchParams = Record<string, string | string[] | undefined>;

/** The filters of a list page, read from its query string. Values are passed to the API, which validates them. */
export function listParams(raw: RawSearchParams, filters: readonly string[]) {
  const values = (name: string): string[] => {
    const value = raw[name];
    return (Array.isArray(value) ? value : value ? [value] : []).filter((item) => item !== "");
  };

  const requestedOffset = Number(values("offset")[0] ?? "0");
  const offset = Number.isInteger(requestedOffset) && requestedOffset >= 0 ? requestedOffset : 0;

  const query: Record<string, string[]> = {};
  const echo = new URLSearchParams();
  for (const name of filters) {
    const list = values(name);
    if (list.length > 0) {
      query[name] = list;
      list.forEach((item) => echo.append(name, item));
    }
  }
  // The API returns at most `limit` rows and sets `nextOffset` itself, so the page size is all it needs.
  const apiQuery: Record<string, string[]> = { ...query, limit: [String(PAGE_SIZE)], offset: [String(offset)] };
  return { offset, echo, filters: query, query: apiQuery };
}
