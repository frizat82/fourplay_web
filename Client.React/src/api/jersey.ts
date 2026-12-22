import { http } from './http';

export async function getAllJerseys(season: number, week: number) {
  const { data } = await http.get<Record<string, string>>(`/api/jerseys/${season}/${week}`);
  return data;
}
