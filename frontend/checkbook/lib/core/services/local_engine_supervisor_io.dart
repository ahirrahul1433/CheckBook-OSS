import 'dart:async';
import 'dart:convert';
import 'dart:io';
import 'dart:math';

import 'package:flutter/foundation.dart' show debugPrint;

import 'local_engine_watchdog.dart';

class _EngineSecrets {
  const _EngineSecrets({
    required this.dbPassword,
    required this.jwtKey,
    required this.dataProtectionKey,
    required this.bootstrapAdminPassword,
  });

  final String dbPassword;
  final String jwtKey;
  final String dataProtectionKey;
  final String bootstrapAdminPassword;
}

class LocalEngineSupervisor {
  LocalEngineSupervisor._();

  static final LocalEngineSupervisor instance = LocalEngineSupervisor._();

  static const int pgPort = 55432;
  static const int apiPort = 5062;
  static const String pgDatabase = 'checkbook_db';
  static const String pgUser = 'checkbook';
  static const String localApiBaseUrl = 'http://127.0.0.1:5062/api/';
  static const String defaultInitialAdminPassword = 'CheckBook@OfficeSetup2026!';

  static const int maxApiLogBytes = 5 * 1024 * 1024; // 5 MB rotating log

  Process? _apiProcess;
  _RotatingProcessLogSink? _apiLogSink;
  StreamSubscription<List<int>>? _stdoutSub;
  StreamSubscription<List<int>>? _stderrSub;
  bool _startedPgByUs = false;
  bool _isRunning = false;
  bool _isShuttingDown = false;
  Future<void>? _startInFlight;
  late final LocalEngineWatchdog _watchdog = LocalEngineWatchdog(
    healthCheck: _isApiHealthy,
    restartEngine: _restartForWatchdog,
    isProcessAlive: () => _isRunning || _apiProcess != null,
    log: debugPrint,
  );

  bool get isRunning => _isRunning;

  bool isLocalEngineUri(Uri uri) {
    if (!hasBundledEngine) return false;
    final host = uri.host.toLowerCase();
    return (host == '127.0.0.1' || host == 'localhost') && uri.port == apiPort;
  }

  String get _exeDir => File(Platform.resolvedExecutable).parent.path;

  String get _backendDir => '$_exeDir${Platform.pathSeparator}backend';
  String get _backendExe => '$_backendDir${Platform.pathSeparator}CheckBook.API.exe';
  String get _pgBinDir =>
      '$_exeDir${Platform.pathSeparator}pgsql${Platform.pathSeparator}bin';
  String get _pgCtlExe => '$_pgBinDir${Platform.pathSeparator}pg_ctl.exe';
  String get _initDbExe => '$_pgBinDir${Platform.pathSeparator}initdb.exe';
  String get _psqlExe => '$_pgBinDir${Platform.pathSeparator}psql.exe';

  String get dataRoot {
    final programData = Platform.environment['PROGRAMDATA'] ?? r'C:\ProgramData';
    final sep = Platform.pathSeparator;
    return '$programData${sep}CheckBook';
  }

  String get _pgDataDir => '$dataRoot${Platform.pathSeparator}pgdata';
  String get _backupsDir => '$dataRoot${Platform.pathSeparator}backups';
  String get _logsDir => '$dataRoot${Platform.pathSeparator}logs';
  String get _secretsDir => '$dataRoot${Platform.pathSeparator}secrets';
  String get _secretsFilePath =>
      '$_secretsDir${Platform.pathSeparator}engine_secrets.json';

  bool get hasBundledEngine {
    if (!Platform.isWindows) return false;
    return File(_backendExe).existsSync() && File(_pgCtlExe).existsSync();
  }

  Future<void> ensureStarted({void Function(String status)? onStatus}) async {
    if (!hasBundledEngine) return;
    _isShuttingDown = false;
    if (_isRunning && _apiProcess != null && await _isApiHealthy()) {
      _watchdog.start();
      return;
    }
    _startInFlight ??= _startInternal(onStatus: onStatus);
    try {
      await _startInFlight;
      _watchdog.start();
    } finally {
      _startInFlight = null;
    }
  }

  /// Attempts background recovery if the bundled local API process exited or
  /// became unresponsive. Safe to call concurrently from multiple requests.
  Future<bool> recoverIfNeeded() async {
    if (!hasBundledEngine || _isShuttingDown) return false;
    _watchdog.start();
    return _watchdog.recoverIfNeeded();
  }

  Future<bool> _restartForWatchdog() async {
    if (!hasBundledEngine || _isShuttingDown) return false;
    await _stopApiProcessOnly();
    _startInFlight ??= _startInternal();
    try {
      await _startInFlight;
      return _isRunning;
    } finally {
      _startInFlight = null;
    }
  }

  Future<void> _startInternal({void Function(String status)? onStatus}) async {
    onStatus?.call('Preparing CheckBook data directories...');
    await Directory(_pgDataDir).create(recursive: true);
    await Directory(_backupsDir).create(recursive: true);
    await Directory(_logsDir).create(recursive: true);
    await Directory(_secretsDir).create(recursive: true);

    final secrets = await _loadOrCreateSecrets();

    if (await _isApiHealthy()) {
      _isRunning = true;
      return;
    }

    onStatus?.call('Starting local database...');
    await _ensurePostgresRunning(secrets.dbPassword);

    onStatus?.call('Starting local database...');
    await _ensureDatabaseExists(secrets.dbPassword, onStatus: onStatus);

    onStatus?.call('Starting CheckBook engine...');
    await _startApiProcess(secrets);

    onStatus?.call('Starting CheckBook engine...');
    final deadline = DateTime.now().add(const Duration(seconds: 60));
    while (DateTime.now().isBefore(deadline)) {
      if (await _isApiHealthy()) {
        _isRunning = true;
        return;
      }
      await Future<void>.delayed(const Duration(milliseconds: 500));
    }

    throw StateError(
      'CheckBook local engine did not become ready within 60 seconds. Check $_logsDir\\api.log.',
    );
  }

  Future<_EngineSecrets> _loadOrCreateSecrets() async {
    final file = File(_secretsFilePath);
    if (await file.exists()) {
      try {
        final parsed = jsonDecode(await file.readAsString());
        if (parsed is Map) {
          final dbPass = parsed['dbPassword']?.toString() ?? '';
          final jwtKey = parsed['jwtKey']?.toString() ?? '';
          final dpKey = parsed['dataProtectionKey']?.toString() ?? '';
          final adminPass = parsed['bootstrapAdminPassword']?.toString() ??
              defaultInitialAdminPassword;
          if (dbPass.length >= 16 && jwtKey.length >= 32 && dpKey.length >= 32) {
            return _EngineSecrets(
              dbPassword: dbPass,
              jwtKey: jwtKey,
              dataProtectionKey: dpKey,
              bootstrapAdminPassword: adminPass,
            );
          }
        }
      } catch (e) {
        debugPrint('LocalEngineSupervisor: recreating invalid secrets file: $e');
      }
    }

    final generated = _EngineSecrets(
      dbPassword: _randomToken(32),
      jwtKey: _randomToken(64),
      dataProtectionKey: _randomToken(64),
      bootstrapAdminPassword: defaultInitialAdminPassword,
    );
    await file.writeAsString(
      const JsonEncoder.withIndent('  ').convert({
        'dbPassword': generated.dbPassword,
        'jwtKey': generated.jwtKey,
        'dataProtectionKey': generated.dataProtectionKey,
        'bootstrapAdminPassword': generated.bootstrapAdminPassword,
      }),
    );
    return generated;
  }

  static String _randomToken(int length) {
    const chars =
        'ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789';
    final rng = Random.secure();
    return List.generate(length, (_) => chars[rng.nextInt(chars.length)]).join();
  }

  Future<void> _ensurePostgresRunning(String dbPassword) async {
    final pgVersionFile =
        File('$_pgDataDir${Platform.pathSeparator}PG_VERSION');
    if (!await pgVersionFile.exists()) {
      final pwFile = File('$_secretsDir${Platform.pathSeparator}.pgpass_init.tmp');
      try {
        await pwFile.writeAsString(dbPassword);
        final initResult = await Process.run(
          _initDbExe,
          [
            '-D',
            _pgDataDir,
            '-U',
            pgUser,
            '--pwfile=${pwFile.path}',
            '-E',
            'UTF8',
            '--auth=scram-sha-256',
            '--no-locale',
          ],
          workingDirectory: _pgBinDir,
          runInShell: false,
        ).timeout(const Duration(seconds: 60));
        if (initResult.exitCode != 0) {
          throw StateError(
            'PostgreSQL initdb failed (${initResult.exitCode}): ${initResult.stderr}',
          );
        }
      } finally {
        if (await pwFile.exists()) {
          await pwFile.delete();
        }
      }

      final confFile =
          File('$_pgDataDir${Platform.pathSeparator}postgresql.conf');
      if (await confFile.exists()) {
        await confFile.writeAsString(
          "\n# CheckBook All-in-One Isolated Local Port\nlisten_addresses = '127.0.0.1'\nport = $pgPort\nmax_connections = 50\nshared_buffers = 128MB\n",
          mode: FileMode.append,
        );
      }
    }

    if (await _isPortOpen('127.0.0.1', pgPort)) {
      return;
    }

    final pgLog = '$_logsDir${Platform.pathSeparator}postgres.log';
    String psQuote(String v) => "'${v.replaceAll("'", "''")}'";
    String winArg(String v) => '"${v.replaceAll('"', '\\"')}"';
    final pgArgs =
        '-D ${winArg(_pgDataDir)} -l ${winArg(pgLog)} -o ${winArg('-p $pgPort -h 127.0.0.1')} start';
    final psCmd =
        'Start-Process -FilePath ${psQuote(_pgCtlExe)} '
        '-ArgumentList ${psQuote(pgArgs)} '
        '-WorkingDirectory ${psQuote(_pgBinDir)} -WindowStyle Hidden';
    await Process.run(
      'powershell.exe',
      ['-NoProfile', '-WindowStyle', 'Hidden', '-Command', psCmd],
      runInShell: false,
    ).timeout(const Duration(seconds: 15));

    final pgDeadline = DateTime.now().add(const Duration(seconds: 30));
    bool pgReady = false;
    while (DateTime.now().isBefore(pgDeadline)) {
      if (await _isPortOpen('127.0.0.1', pgPort)) {
        pgReady = true;
        break;
      }
      await Future<void>.delayed(const Duration(milliseconds: 300));
    }

    if (!pgReady) {
      String tail = '';
      try {
        final f = File(pgLog);
        if (await f.exists()) {
          final lines = await f.readAsLines();
          tail = lines.skip(lines.length > 8 ? lines.length - 8 : 0).join('\n');
        }
      } catch (_) {}
      throw StateError(
        'PostgreSQL 16 did not start on port $pgPort within 30s.${tail.isEmpty ? '' : '\n$tail'}',
      );
    }
    _startedPgByUs = true;
  }

  static bool isTransientPostgresStartupError(String output) {
    final lower = output.toLowerCase();
    return lower.contains('starting up') ||
        lower.contains('in recovery mode') ||
        lower.contains('not yet accepting connections') ||
        lower.contains('could not connect') ||
        lower.contains('connection refused') ||
        lower.contains('connection reset') ||
        lower.contains('server closed the connection unexpectedly') ||
        lower.contains('timeout');
  }

  Future<void> _ensureDatabaseExists(
    String dbPassword, {
    void Function(String status)? onStatus,
  }) async {
    final env = <String, String>{
      ...Platform.environment,
      'PGPASSWORD': dbPassword,
    };

    final deadline = DateTime.now().add(const Duration(seconds: 30));
    late ProcessResult checkResult;
    while (true) {
      checkResult = await Process.run(
        _psqlExe,
        [
          '-h',
          '127.0.0.1',
          '-p',
          '$pgPort',
          '-U',
          pgUser,
          '-d',
          'postgres',
          '-tAc',
          "SELECT 1 FROM pg_database WHERE datname='$pgDatabase'",
        ],
        environment: env,
        runInShell: false,
      );

      if (checkResult.exitCode == 0) {
        break;
      }

      final stderrText = checkResult.stderr.toString();
      final combined = '$stderrText\n${checkResult.stdout}';
      if (!isTransientPostgresStartupError(combined) ||
          !DateTime.now().isBefore(deadline)) {
        throw StateError(
          'PostgreSQL readiness check failed (${checkResult.exitCode}): $stderrText',
        );
      }

      onStatus?.call('Starting local database...');
      await Future<void>.delayed(const Duration(milliseconds: 500));
    }

    if (checkResult.stdout.toString().trim() != '1') {
      final createResult = await Process.run(
        _psqlExe,
        [
          '-h',
          '127.0.0.1',
          '-p',
          '$pgPort',
          '-U',
          pgUser,
          '-d',
          'postgres',
          '-c',
          'CREATE DATABASE "$pgDatabase" ENCODING \'UTF8\';',
        ],
        environment: env,
        runInShell: false,
      );
      if (createResult.exitCode != 0) {
        throw StateError(
          'Failed to create $pgDatabase (${createResult.exitCode}): ${createResult.stderr}',
        );
      }
    }
  }

  Future<void> _startApiProcess(_EngineSecrets secrets) async {
    final connStr =
        'Host=127.0.0.1;Port=$pgPort;Database=$pgDatabase;Username=$pgUser;Password=${secrets.dbPassword};Keepalive=30;Timeout=15;Command Timeout=30;Pooling=true';

    final env = <String, String>{
      ...Platform.environment,
      'ASPNETCORE_URLS': 'http://127.0.0.1:$apiPort',
      'ASPNETCORE_ENVIRONMENT': 'Production',
      'ConnectionStrings__DefaultConnection': connStr,
      'RUN_MIGRATIONS_ON_STARTUP': 'true',
      'BOOTSTRAP_ADMIN_ENABLED': 'true',
      'BOOTSTRAP_ADMIN_USERNAME': 'admin',
      'BOOTSTRAP_ADMIN_PASSWORD': secrets.bootstrapAdminPassword,
      'Jwt__Key': secrets.jwtKey,
      'Jwt__Issuer': 'CheckBookAPI',
      'Jwt__Audience': 'CheckBookApp',
      'DATA_PROTECTION_KEY': secrets.dataProtectionKey,
      'Backup__PostgresBinDirectory': _pgBinDir,
      'Backup__BackupDirectory': _backupsDir,
    };

    await _closeApiLogStreams();

    final proc = await Process.start(
      _backendExe,
      const [],
      workingDirectory: _backendDir,
      environment: env,
      runInShell: false,
      mode: ProcessStartMode.normal,
    );
    _apiProcess = proc;

    final logSink = _RotatingProcessLogSink(
      logPath: '$_logsDir${Platform.pathSeparator}api.log',
      rotatedPath: '$_logsDir${Platform.pathSeparator}api.1.log',
      maxBytes: maxApiLogBytes,
    );
    _apiLogSink = logSink;

    const decoder = Utf8Decoder(allowMalformed: true);
    _stdoutSub = proc.stdout.listen(
      (bytes) => logSink.writeText(decoder.convert(bytes)),
      onError: (Object err) => debugPrint('LocalEngineSupervisor stdout error: $err'),
      cancelOnError: false,
    );
    _stderrSub = proc.stderr.listen(
      (bytes) => logSink.writeText(decoder.convert(bytes)),
      onError: (Object err) => debugPrint('LocalEngineSupervisor stderr error: $err'),
      cancelOnError: false,
    );

    unawaited(proc.exitCode.then((code) async {
      if (identical(_apiProcess, proc)) {
        _apiProcess = null;
        _isRunning = false;
      }
      await _closeApiLogStreams();
      if (!_isShuttingDown) {
        debugPrint('LocalEngineSupervisor: CheckBook.API exited unexpectedly with code $code');
        _watchdog.notifyProcessExited(code);
      }
    }));
  }

  Future<void> _closeApiLogStreams() async {
    final outSub = _stdoutSub;
    final errSub = _stderrSub;
    final sink = _apiLogSink;
    _stdoutSub = null;
    _stderrSub = null;
    _apiLogSink = null;

    await outSub?.cancel();
    await errSub?.cancel();
    await sink?.close();
  }

  Future<void> _stopApiProcessOnly() async {
    _isRunning = false;
    final proc = _apiProcess;
    _apiProcess = null;
    if (proc != null) {
      try {
        proc.kill(ProcessSignal.sigterm);
        await proc.exitCode.timeout(
          const Duration(seconds: 4),
          onTimeout: () {
            proc.kill(ProcessSignal.sigkill);
            return -1;
          },
        );
      } catch (e) {
        debugPrint('LocalEngineSupervisor: API stop warning: $e');
      }
    }
    await _closeApiLogStreams();
  }

  Future<bool> _isPortOpen(String host, int port) async {
    try {
      final socket = await Socket.connect(
        host,
        port,
        timeout: const Duration(milliseconds: 500),
      );
      await socket.close();
      return true;
    } catch (_) {
      return false;
    }
  }

  Future<bool> _isApiHealthy() async {
    final client = HttpClient()
      ..connectionTimeout = const Duration(seconds: 2);
    try {
      final request = await client.getUrl(
        Uri.parse('http://127.0.0.1:$apiPort/health/ready'),
      );
      final response =
          await request.close().timeout(const Duration(seconds: 3));
      await response.drain<void>();
      return response.statusCode == 200;
    } catch (_) {
      return false;
    } finally {
      client.close(force: true);
    }
  }

  Future<void> shutdown() async {
    if (!hasBundledEngine) return;
    _isShuttingDown = true;
    _watchdog.stop();
    await _stopApiProcessOnly();

    if (_startedPgByUs) {
      _startedPgByUs = false;
      try {
        await Process.run(
          _pgCtlExe,
          ['-D', _pgDataDir, '-m', 'fast', '-w', 'stop'],
          runInShell: false,
        ).timeout(const Duration(seconds: 15));
      } catch (e) {
        debugPrint('LocalEngineSupervisor: PG stop warning: $e');
      }
    }
  }
}

class _RotatingProcessLogSink {
  _RotatingProcessLogSink({
    required this.logPath,
    required this.rotatedPath,
    required this.maxBytes,
  });

  final String logPath;
  final String rotatedPath;
  final int maxBytes;

  IOSink? _sink;
  int _bytesWritten = 0;
  bool _closed = false;
  Future<void> _writeChain = Future<void>.value();

  void writeText(String text) {
    if (_closed || text.isEmpty) return;
    _writeChain = _writeChain.then((_) async {
      if (_closed) return;
      try {
        _ensureOpen();
        final encodedLen = utf8.encode(text).length;
        if (_bytesWritten + encodedLen > maxBytes && _bytesWritten > 0) {
          await _rotate();
          _ensureOpen();
        }
        _sink?.write(text);
        _bytesWritten += encodedLen;
      } catch (_) {}
    });
  }

  void _ensureOpen() {
    if (_sink != null) return;
    final file = File(logPath);
    if (file.existsSync()) {
      _bytesWritten = file.lengthSync();
      if (_bytesWritten >= maxBytes) {
        _rotateSync();
      }
    } else {
      _bytesWritten = 0;
    }
    _sink = file.openWrite(mode: FileMode.append);
  }

  void _rotateSync() {
    try {
      final backup = File(rotatedPath);
      if (backup.existsSync()) {
        backup.deleteSync();
      }
      final current = File(logPath);
      if (current.existsSync()) {
        current.renameSync(rotatedPath);
      }
    } catch (_) {}
    _bytesWritten = 0;
  }

  Future<void> _rotate() async {
    try {
      await _sink?.flush();
      await _sink?.close();
    } catch (_) {}
    _sink = null;
    _rotateSync();
  }

  Future<void> close() async {
    _closed = true;
    await _writeChain;
    try {
      await _sink?.flush();
      await _sink?.close();
    } catch (_) {}
    _sink = null;
  }
}