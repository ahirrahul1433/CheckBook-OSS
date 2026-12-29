using CheckBook.Domain.Common.Exceptions;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;
using System.Net;
using System.Text.Json;
using System.Threading.Tasks;

namespace CheckBook.API.Middleware
{
    public class ExceptionMiddleware
    {
        private readonly RequestDelegate _next;
        private readonly ILogger<ExceptionMiddleware> _logger;
        private readonly IHostEnvironment _env;

        public ExceptionMiddleware(RequestDelegate next, ILogger<ExceptionMiddleware> logger, IHostEnvironment env)
        {
            _next = next;
            _logger = logger;
            _env = env;
        }

        public async Task InvokeAsync(HttpContext httpContext)
        {
            try
            {
                await _next(httpContext);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Something went wrong: {Message}", ex.Message);
                await HandleExceptionAsync(httpContext, ex, _env);
            }
        }

        private static Task HandleExceptionAsync(HttpContext context, Exception exception, IHostEnvironment env)
        {
            if (context.Response.HasStarted)
            {
                return Task.CompletedTask;
            }

            context.Response.ContentType = "application/json";

            var response = new 
            {
                success = false,
                message = env.IsDevelopment() ? exception.Message : "Request could not be completed.",
                errorCode = "INTERNAL_ERROR"
            };

            switch (exception)
            {
                case BusinessException be:
                    context.Response.StatusCode = be.HttpStatusCode;
                    // Expose business rules safely to the client even in production
                    response = response with { message = be.Message, errorCode = be.ErrorCode };
                    break;
                case ValidationException _:
                    context.Response.StatusCode = (int)HttpStatusCode.BadRequest;
                    // Expose validation errors safely to the client even in production
                    response = response with { message = exception.Message, errorCode = "VALIDATION_ERROR" };
                    break;
                case InvalidOperationException _:
                case ArgumentException _:
                    context.Response.StatusCode = (int)HttpStatusCode.BadRequest;
                    // Do NOT expose message in production, could leak DB structures
                    response = response with { errorCode = "BAD_REQUEST" };
                    break;
                case KeyNotFoundException _:
                    context.Response.StatusCode = (int)HttpStatusCode.NotFound;
                    response = response with { message = "Resource not found.", errorCode = "NOT_FOUND" };
                    break;
                case DbUpdateConcurrencyException _:
                    context.Response.StatusCode = (int)HttpStatusCode.Conflict;
                    response = response with { message = "Record was modified by another user. Please reload and try again.", errorCode = "CONCURRENCY_CONFLICT" };
                    break;
                case TenantContextViolationException _:
                case UnauthorizedAccessException _:
                    context.Response.StatusCode = (int)HttpStatusCode.Forbidden;
                    response = response with
                    {
                        message = exception is TenantContextViolationException
                            ? "Cross-tenant operation is not permitted."
                            : "You do not have permission to perform this action.",
                        errorCode = "FORBIDDEN"
                    };
                    break;
                default:
                    context.Response.StatusCode = (int)HttpStatusCode.InternalServerError;
                    break;
            }

            var jsonResponse = JsonSerializer.Serialize(response);
            return context.Response.WriteAsync(jsonResponse);
        }
    }
}

