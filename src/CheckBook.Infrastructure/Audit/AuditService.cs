using CheckBook.Application.Common.Interfaces;
using CheckBook.Application.Masters.DTOs;
using CheckBook.Domain.Audit;
using CheckBook.Infrastructure.Persistence;
using ClosedXML.Excel;
using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;

namespace CheckBook.Infrastructure.Audit
{
    public class AuditService(ApplicationDbContext context) : IAuditService, IMcaEditLogService
    {
        private readonly ApplicationDbContext _context = context;

        public async Task<List<AuditLog>> GetByEntityAsync(int companyId, string entityType, int entityId)
        {
            return await _context.AuditLogs
                .Where(a => a.CompanyId == companyId && a.EntityType == entityType && a.EntityId == entityId)
                .OrderByDescending(a => a.Timestamp)
                .ToListAsync();
        }

        public async Task<List<AuditLog>> GetByCompanyAsync(int companyId, DateTime? from, DateTime? to, int page, int pageSize)
        {
            var query = _context.AuditLogs.Where(a => a.CompanyId == companyId);

            if (from.HasValue) query = query.Where(a => a.Timestamp >= from.Value);
            if (to.HasValue) query = query.Where(a => a.Timestamp <= to.Value);

            return await query
                .OrderByDescending(a => a.Timestamp)
                .Skip((page - 1) * pageSize)
                .Take(pageSize)
                .ToListAsync();
        }

        public async Task<List<AuditEditLogDto>> GetEditLogsAsync(
            int companyId,
            string? entityType = null,
            string? username = null,
            DateTime? fromDate = null,
            DateTime? toDate = null,
            int page = 1,
            int pageSize = 50)
        {
            if (page < 1) page = 1;
            if (pageSize < 1 || pageSize > 500) pageSize = 50;

            var query = BuildFilteredQuery(companyId, entityType, username, fromDate, toDate);
            var logs = await query
                .OrderByDescending(a => a.Timestamp)
                .ThenByDescending(a => a.Id)
                .Skip((page - 1) * pageSize)
                .Take(pageSize)
                .ToListAsync();

            return logs.Select(l => new AuditEditLogDto
            {
                Id = l.Id,
                Username = l.Username,
                Action = l.Action,
                EntityType = l.EntityType,
                EntityId = l.EntityId,
                OldValues = l.OldValues,
                NewValues = l.NewValues,
                Timestamp = l.Timestamp,
                FieldDiffs = ParseFieldDiffs(l.OldValues, l.NewValues)
            }).ToList();
        }

        public async Task<byte[]> ExportEditLogExcelAsync(
            int companyId,
            string? entityType = null,
            string? username = null,
            DateTime? fromDate = null,
            DateTime? toDate = null)
        {
            var logs = await GetEditLogsAsync(companyId, entityType, username, fromDate, toDate, page: 1, pageSize: 500);

            using var workbook = new XLWorkbook();
            var ws = workbook.Worksheets.Add("MCA Edit Log");

            ws.Cell(1, 1).Value = "Timestamp (UTC)";
            ws.Cell(1, 2).Value = "Username";
            ws.Cell(1, 3).Value = "Action";
            ws.Cell(1, 4).Value = "Entity Type";
            ws.Cell(1, 5).Value = "Entity ID";
            ws.Cell(1, 6).Value = "Field Changed";
            ws.Cell(1, 7).Value = "Old Value";
            ws.Cell(1, 8).Value = "New Value";

            var header = ws.Range(1, 1, 1, 8);
            header.Style.Font.Bold = true;
            header.Style.Fill.BackgroundColor = XLColor.FromHtml("#EEF2F6");

            int r = 2;
            foreach (var log in logs)
            {
                if (log.FieldDiffs.Count == 0)
                {
                    ws.Cell(r, 1).Value = log.Timestamp.ToString("yyyy-MM-dd HH:mm:ss");
                    ws.Cell(r, 2).Value = log.Username;
                    ws.Cell(r, 3).Value = log.Action;
                    ws.Cell(r, 4).Value = log.EntityType;
                    ws.Cell(r, 5).Value = log.EntityId;
                    ws.Cell(r, 6).Value = "(Summary)";
                    ws.Cell(r, 7).Value = log.OldValues ?? string.Empty;
                    ws.Cell(r, 8).Value = log.NewValues ?? string.Empty;
                    r++;
                }
                else
                {
                    foreach (var diff in log.FieldDiffs)
                    {
                        ws.Cell(r, 1).Value = log.Timestamp.ToString("yyyy-MM-dd HH:mm:ss");
                        ws.Cell(r, 2).Value = log.Username;
                        ws.Cell(r, 3).Value = log.Action;
                        ws.Cell(r, 4).Value = log.EntityType;
                        ws.Cell(r, 5).Value = log.EntityId;
                        ws.Cell(r, 6).Value = diff.FieldName;
                        ws.Cell(r, 7).Value = diff.OldValue ?? "—";
                        ws.Cell(r, 8).Value = diff.NewValue ?? "—";
                        r++;
                    }
                }
            }

            ws.Columns().AdjustToContents();
            using var ms = new MemoryStream();
            workbook.SaveAs(ms);
            return ms.ToArray();
        }

        private IQueryable<AuditLog> BuildFilteredQuery(
            int companyId,
            string? entityType,
            string? username,
            DateTime? fromDate,
            DateTime? toDate)
        {
            var query = _context.AuditLogs
                .AsNoTracking()
                .Where(a => a.CompanyId == companyId);

            if (!string.IsNullOrWhiteSpace(entityType))
            {
                var et = entityType.Trim();
                query = query.Where(a => a.EntityType == et);
            }
            if (!string.IsNullOrWhiteSpace(username))
            {
                var u = username.Trim();
                query = query.Where(a => a.Username == u);
            }
            if (fromDate.HasValue)
            {
                var fromUtc = DateTime.SpecifyKind(fromDate.Value.Date, DateTimeKind.Utc);
                query = query.Where(a => a.Timestamp >= fromUtc);
            }
            if (toDate.HasValue)
            {
                var toExclUtc = DateTime.SpecifyKind(toDate.Value.Date.AddDays(1), DateTimeKind.Utc);
                query = query.Where(a => a.Timestamp < toExclUtc);
            }

            return query;
        }

        public static List<FieldDiffDto> ParseFieldDiffs(string? oldValuesJson, string? newValuesJson)
        {
            var oldMap = ParseFlatJsonMap(oldValuesJson);
            var newMap = ParseFlatJsonMap(newValuesJson);
            var diffs = new List<FieldDiffDto>();

            var allKeys = new HashSet<string>(oldMap.Keys, StringComparer.OrdinalIgnoreCase);
            foreach (var k in newMap.Keys) allKeys.Add(k);

            foreach (var key in allKeys.OrderBy(k => k, StringComparer.OrdinalIgnoreCase))
            {
                if (string.Equals(key, "xmin", StringComparison.OrdinalIgnoreCase))
                    continue;

                oldMap.TryGetValue(key, out var oldVal);
                newMap.TryGetValue(key, out var newVal);

                if (oldMap.Count > 0 && newMap.Count > 0)
                {
                    if (!string.Equals(oldVal, newVal, StringComparison.Ordinal))
                    {
                        diffs.Add(new FieldDiffDto
                        {
                            FieldName = key,
                            OldValue = oldVal,
                            NewValue = newVal
                        });
                    }
                }
                else
                {
                    // Create or Delete record: include meaningful non-empty changed/initial fields
                    if (oldVal != null || !string.IsNullOrEmpty(newVal))
                    {
                        diffs.Add(new FieldDiffDto
                        {
                            FieldName = key,
                            OldValue = oldVal,
                            NewValue = newVal
                        });
                    }
                }
            }

            return diffs;
        }

        private static Dictionary<string, string?> ParseFlatJsonMap(string? json)
        {
            var dict = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
            if (string.IsNullOrWhiteSpace(json)) return dict;

            try
            {
                using var doc = JsonDocument.Parse(json);
                if (doc.RootElement.ValueKind != JsonValueKind.Object) return dict;

                foreach (var prop in doc.RootElement.EnumerateObject())
                {
                    dict[prop.Name] = prop.Value.ValueKind switch
                    {
                        JsonValueKind.Null or JsonValueKind.Undefined => null,
                        JsonValueKind.String => prop.Value.GetString(),
                        JsonValueKind.True => "true",
                        JsonValueKind.False => "false",
                        JsonValueKind.Number => prop.Value.GetRawText(),
                        _ => prop.Value.GetRawText()
                    };
                }
            }
            catch (JsonException)
            {
                // Ignore malformed historical audit JSON
            }

            return dict;
        }
    }
}
