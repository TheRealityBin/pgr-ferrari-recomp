// Storage, GamerServices and Net (offline) for the Zune game.
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Threading;
using Microsoft.Xna.Framework.PcPort;

namespace Microsoft.Xna.Framework.Storage
{
    public class StorageContainer : IDisposable
    {
        internal StorageContainer(StorageDevice dev, string name)
        {
            StorageDevice = dev; TitleName = name;
            Path = System.IO.Path.Combine(Pc.SaveDirectory, Sanitize(name));
            Directory.CreateDirectory(Path);
        }
        static string Sanitize(string s) { foreach (var c in System.IO.Path.GetInvalidFileNameChars()) s = s.Replace(c, '_'); return s; }
        /// Folder that holds the game (PGRZune.exe + Content). The game appends "\Content\..." itself.
        public static string TitleLocation => Pc.GameDirectory.TrimEnd('/', '\\');
        public string Path { get; }
        public string TitleName { get; }
        public StorageDevice StorageDevice { get; }
        public bool IsDisposed { get; private set; }
        public void Dispose() { IsDisposed = true; }
    }

    public sealed class StorageDevice
    {
        internal StorageDevice() { }
        public bool IsConnected => true;
        public long FreeSpace => 1L << 32;
        public long TotalSpace => 1L << 33;
        public StorageContainer OpenContainer(string titleName) => new StorageContainer(this, titleName);
    }
}

namespace Microsoft.Xna.Framework.GamerServices
{
    using Microsoft.Xna.Framework.Storage;

    public enum RacingCameraAngle { Back, Front, Inside }
    public enum ControllerSensitivity { Low, Medium, High }
    public enum GameDifficulty { Easy, Normal, Hard }

    public class GameDefaults
    {
        internal GameDefaults() { }
        public bool AccelerateWithButtons => false;
        public bool BrakeWithButtons => false;
        public RacingCameraAngle RacingCameraAngle => RacingCameraAngle.Back;
        public bool AutoAim => false;
        public bool AutoCenter => false;
        public bool InvertYAxis => false;
        public bool ManualTransmission => false;
        public bool MoveWithRightThumbStick => false;
        public ControllerSensitivity ControllerSensitivity => ControllerSensitivity.Medium;
        public GameDifficulty GameDifficulty => GameDifficulty.Normal;
    }

    public abstract class Gamer
    {
        public string Gamertag { get; protected set; } = "Player";
        public string DisplayName => Gamertag;
        public object Tag { get; set; }
        public bool IsDisposed { get; protected set; }
        public static SignedInGamerCollection SignedInGamers => SignedInGamerCollection.Instance;
        public override string ToString() => Gamertag;
    }

    public sealed class SignedInGamer : Gamer
    {
        internal SignedInGamer(string tag) { Gamertag = tag; }
        public PlayerIndex PlayerIndex => PlayerIndex.One;
        public GameDefaults GameDefaults { get; } = new GameDefaults();
        public bool IsGuest => false;
        public bool IsSignedInToLive => false;
    }

    public class GamerCollection<T> : ReadOnlyCollection<T>, IEnumerable<T> where T : Gamer
    {
        internal GamerCollection(IList<T> list) : base(list) { }
        public new GamerCollectionEnumerator GetEnumerator() => new GamerCollectionEnumerator(this);
        IEnumerator<T> IEnumerable<T>.GetEnumerator() => GetEnumerator();

        public struct GamerCollectionEnumerator : IEnumerator<T>
        {
            readonly GamerCollection<T> _c; int _i;
            internal GamerCollectionEnumerator(GamerCollection<T> c) { _c = c; _i = -1; }
            public T Current => _c[_i];
            object System.Collections.IEnumerator.Current => Current;
            public bool MoveNext() => ++_i < _c.Count;
            public void Reset() { _i = -1; }
            public void Dispose() { }
        }
    }

    public sealed class SignedInGamerCollection : GamerCollection<SignedInGamer>
    {
        internal static readonly SignedInGamerCollection Instance =
            new SignedInGamerCollection(new List<SignedInGamer> { new SignedInGamer(Pc.Config.Get("name", "Player")) });
        SignedInGamerCollection(IList<SignedInGamer> l) : base(l) { }
        public SignedInGamer this[PlayerIndex i] => Count > (int)i ? this[(int)i] : null;
    }

    sealed class DoneResult : IAsyncResult
    {
        public DoneResult(object state) { AsyncState = state; }
        public object AsyncState { get; }
        public WaitHandle AsyncWaitHandle { get; } = new ManualResetEvent(true);
        public bool CompletedSynchronously => true;
        public bool IsCompleted => true;
    }

    public static class Guide
    {
        static readonly StorageDevice _device = new StorageDevice();
        public static bool IsVisible => false;
        public static bool IsTrialMode => false;
        public static IAsyncResult BeginShowStorageDeviceSelector(PlayerIndex player, AsyncCallback callback, object state)
        {
            var r = new DoneResult(state);
            callback?.Invoke(r);
            return r;
        }
        public static IAsyncResult BeginShowStorageDeviceSelector(AsyncCallback callback, object state) => BeginShowStorageDeviceSelector(PlayerIndex.One, callback, state);
        public static StorageDevice EndShowStorageDeviceSelector(IAsyncResult result) => _device;
    }
}

namespace Microsoft.Xna.Framework.Net
{
    using Microsoft.Xna.Framework.GamerServices;

    // Zune wireless multiplayer. Offline for now: every entry point reports "network not available", which PGR handles.
    public enum NetworkSessionType { Local, SystemLink, PlayerMatch, Ranked }
    public enum NetworkSessionState { Lobby, Playing, Ended }
    public enum NetworkSessionJoinError { SessionNotFound, SessionNotJoinable, SessionFull }
    public enum NetworkSessionEndReason { ClientSignedOut, HostEndedSession, RemovedByHost, Disconnected }
    [Flags] public enum SendDataOptions { None = 0, Reliable = 1, InOrder = 2, ReliableInOrder = 3, Chat = 4 }

    public class NetworkException : Exception { public NetworkException() { } public NetworkException(string m) : base(m) { } }
    public class NetworkNotAvailableException : NetworkException { public NetworkNotAvailableException() : base("Zune wireless is not available in this build") { } }
    public class NetworkSessionJoinException : NetworkException
    {
        public NetworkSessionJoinException(NetworkSessionJoinError e) { JoinError = e; }
        public NetworkSessionJoinError JoinError { get; }
    }

    public class GameStartedEventArgs : EventArgs { }
    public class GameEndedEventArgs : EventArgs { }
    public class GamerJoinedEventArgs : EventArgs { public GamerJoinedEventArgs(NetworkGamer g) { Gamer = g; } public NetworkGamer Gamer { get; } }
    public class GamerLeftEventArgs : EventArgs { public GamerLeftEventArgs(NetworkGamer g) { Gamer = g; } public NetworkGamer Gamer { get; } }
    public class NetworkSessionEndedEventArgs : EventArgs { public NetworkSessionEndedEventArgs(NetworkSessionEndReason r) { EndReason = r; } public NetworkSessionEndReason EndReason { get; } }

    public class NetworkSessionProperties
    {
        readonly int?[] _v = new int?[8];
        public int? this[int i] { get => _v[i]; set => _v[i] = value; }
        public int Count => 8;
    }

    public class NetworkGamer : Gamer
    {
        public byte Id { get; protected set; }
        public bool IsLocal { get; protected set; }
        public bool IsHost { get; protected set; }
        public bool IsReady { get; set; }
    }

    public sealed class LocalNetworkGamer : NetworkGamer
    {
        public bool IsDataAvailable => false;
        public int ReceiveData(PacketReader reader, out NetworkGamer sender) { sender = null; return 0; }
        public void SendData(PacketWriter writer, SendDataOptions options) { }
    }

    public sealed class AvailableNetworkSession
    {
        public string HostGamertag { get; internal set; } = "";
        public int OpenPublicGamerSlots { get; internal set; }
        public int CurrentGamerCount { get; internal set; }
    }

    public sealed class AvailableNetworkSessionCollection : ReadOnlyCollection<AvailableNetworkSession>, IDisposable
    {
        internal AvailableNetworkSessionCollection(IList<AvailableNetworkSession> l) : base(l) { }
        public void Dispose() { }
    }

    public sealed class NetworkSession : IDisposable
    {
        NetworkSession() { }
        public static IAsyncResult BeginCreate(NetworkSessionType type, int maxLocalGamers, int maxGamers, int privateSlots, NetworkSessionProperties props, AsyncCallback cb, object state)
            => throw new NetworkNotAvailableException();
        public static NetworkSession EndCreate(IAsyncResult r) => throw new NetworkNotAvailableException();
        public static IAsyncResult BeginFind(NetworkSessionType type, int maxLocalGamers, NetworkSessionProperties props, AsyncCallback cb, object state)
            => throw new NetworkNotAvailableException();
        public static AvailableNetworkSessionCollection EndFind(IAsyncResult r) => throw new NetworkNotAvailableException();
        public static IAsyncResult BeginJoin(AvailableNetworkSession s, AsyncCallback cb, object state) => throw new NetworkNotAvailableException();
        public static NetworkSession EndJoin(IAsyncResult r) => throw new NetworkNotAvailableException();

        public GamerCollection<NetworkGamer> AllGamers { get; } = new GamerCollection<NetworkGamer>(new List<NetworkGamer>());
        public GamerCollection<NetworkGamer> RemoteGamers { get; } = new GamerCollection<NetworkGamer>(new List<NetworkGamer>());
        public GamerCollection<LocalNetworkGamer> LocalGamers { get; } = new GamerCollection<LocalNetworkGamer>(new List<LocalNetworkGamer>());
        public NetworkSessionState SessionState => NetworkSessionState.Ended;
        public bool IsHost => false;
        public bool IsEveryoneReady => false;
        public bool AllowHostMigration { get; set; }
        public bool AllowJoinInProgress { get; set; }
        public int BytesPerSecondReceived => 0;
        public int BytesPerSecondSent => 0;
        public event EventHandler<GameStartedEventArgs> GameStarted;
        public event EventHandler<GameEndedEventArgs> GameEnded;
        public event EventHandler<GamerJoinedEventArgs> GamerJoined;
        public event EventHandler<GamerLeftEventArgs> GamerLeft;
        public event EventHandler<NetworkSessionEndedEventArgs> SessionEnded;
        public void StartGame() { }
        public void EndGame() { }
        public void ResetReady() { }
        public void Update() { }
        public void Dispose() { }
    }

    public class PacketWriter : BinaryWriter
    {
        public PacketWriter() : base(new MemoryStream()) { }
        public int Length => (int)BaseStream.Length;
        public int Position { get => (int)BaseStream.Position; set => BaseStream.Position = value; }
        public void Write(Vector2 v) { Write(v.X); Write(v.Y); }
        public void Write(Vector3 v) { Write(v.X); Write(v.Y); Write(v.Z); }
        public void Write(Vector4 v) { Write(v.X); Write(v.Y); Write(v.Z); Write(v.W); }
        public void Write(Quaternion q) { Write(q.X); Write(q.Y); Write(q.Z); Write(q.W); }
        public void Write(Matrix m) { foreach (var f in new[] { m.M11, m.M12, m.M13, m.M14, m.M21, m.M22, m.M23, m.M24, m.M31, m.M32, m.M33, m.M34, m.M41, m.M42, m.M43, m.M44 }) Write(f); }
    }

    public class PacketReader : BinaryReader
    {
        public PacketReader() : base(new MemoryStream()) { }
        public int Length => (int)BaseStream.Length;
        public int Position { get => (int)BaseStream.Position; set => BaseStream.Position = value; }
        public Vector2 ReadVector2() => new Vector2(ReadSingle(), ReadSingle());
        public Vector3 ReadVector3() => new Vector3(ReadSingle(), ReadSingle(), ReadSingle());
        public Vector4 ReadVector4() => new Vector4(ReadSingle(), ReadSingle(), ReadSingle(), ReadSingle());
        public Quaternion ReadQuaternion() => new Quaternion(ReadSingle(), ReadSingle(), ReadSingle(), ReadSingle());
    }
}
