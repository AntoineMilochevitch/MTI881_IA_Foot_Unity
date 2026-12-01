using UnityEngine;
using UnityEngine.InputSystem;

namespace IAFoot.Game
{
    /// <summary>
    /// Commandes du jeu, avec passage automatique entre le clavier-souris et la manette (dernier appareil utilisé).
    /// Clavier-souris : ZQSD / WASD ou flèches pour bouger, souris pour orienter le joueur, clic gauche pour tirer
    /// (maintenir pour charger), clic droit ou Maj pour tacler, Espace pour sauter.
    /// Manette : stick gauche pour bouger, stick droit pour s'orienter (sinon le joueur regarde où il va),
    /// RT ou A pour tirer, B pour tacler, Y pour sauter.
    /// </summary>
    [RequireComponent(typeof(PlayerController))]
    public class GamePlayerInput : MonoBehaviour
    {
        const float StickDeadZone = 0.3f;
        const float MouseMoveThreshold = 1f;

        PlayerController player;
        InputAction move;
        InputAction aimStick;
        InputAction shoot;
        InputAction tackle;
        InputAction jump;
        int lastPausedFrame = -10;

        /// <summary>Vrai si le dernier appareil utilisé est une manette.</summary>
        public bool UsingGamepad { get; private set; }

        void Awake() => player = GetComponent<PlayerController>();

        void OnEnable()
        {
            move = new InputAction("Move", InputActionType.Value, expectedControlType: "Vector2");
            // Positions physiques des touches : WASD en QWERTY = ZQSD en AZERTY.
            AddKeys("w", "s", "a", "d");
            AddKeys("upArrow", "downArrow", "leftArrow", "rightArrow");
            move.AddBinding("<Gamepad>/leftStick");

            aimStick = new InputAction("Aim", InputActionType.Value, "<Gamepad>/rightStick", expectedControlType: "Vector2");
            shoot = Button("Shoot", "<Mouse>/leftButton", "<Gamepad>/rightTrigger", "<Gamepad>/buttonSouth");
            tackle = Button("Tackle", "<Mouse>/rightButton", "<Keyboard>/leftShift", "<Gamepad>/buttonEast");
            jump = Button("Jump", "<Keyboard>/space", "<Gamepad>/buttonNorth");

            move.Enable();
            aimStick.Enable();
            UsingGamepad = Gamepad.current != null && Mouse.current == null;
        }

        void OnDisable()
        {
            move?.Dispose();
            aimStick?.Dispose();
            shoot?.Dispose();
            tackle?.Dispose();
            jump?.Dispose();
            player.SetMoveInput(Vector3.zero);
            player.SetAimDirection(Vector3.zero);
            player.CancelCharge();
        }

        void Update()
        {
            if (Time.timeScale == 0f) // pause : un tir en cours de charge est annulé
            {
                player.CancelCharge();
                lastPausedFrame = Time.frameCount;
                return;
            }
            if (Time.frameCount <= lastPausedFrame + 1) // l'appui qui a validé « Reprendre » ne doit pas faire tirer
                return;

            UpdateDevice();
            player.SetMoveInput(ToWorld(move.ReadValue<Vector2>()));
            player.SetAimDirection(UsingGamepad ? StickAim() : MouseAim());

            if (shoot.WasPressedThisFrame())
                player.StartCharge();
            if (shoot.WasReleasedThisFrame())
                player.ReleaseCharge();
            if (tackle.WasPressedThisFrame())
                player.Tackle();
            if (jump.WasPressedThisFrame())
                player.Jump();
        }

        void UpdateDevice()
        {
            if (Mouse.current != null && Mouse.current.delta.ReadValue().sqrMagnitude > MouseMoveThreshold * MouseMoveThreshold)
                UsingGamepad = false;
            if (aimStick.ReadValue<Vector2>().magnitude > StickDeadZone)
                UsingGamepad = true;
            foreach (InputAction action in new[] { move, shoot, tackle, jump })
            {
                if (action.activeControl != null && action.IsPressed())
                    UsingGamepad = action.activeControl.device is Gamepad;
            }
            Cursor.visible = !UsingGamepad;
        }

        Vector3 StickAim()
        {
            Vector2 stick = aimStick.ReadValue<Vector2>();
            return stick.magnitude > StickDeadZone ? ToWorld(stick) : Vector3.zero;
        }

        /// <summary>Direction du joueur vers le point visé par la souris, à la hauteur de ses pieds.</summary>
        Vector3 MouseAim()
        {
            Camera cam = Camera.main;
            if (Mouse.current == null || !cam)
                return Vector3.zero;

            Ray ray = cam.ScreenPointToRay(Mouse.current.position.ReadValue());
            var ground = new Plane(Vector3.up, player.Position);
            if (!ground.Raycast(ray, out float distance))
                return Vector3.zero;
            return ray.GetPoint(distance) - player.Position;
        }

        /// <summary>Directions relatives à la caméra : « haut » s'éloigne de l'écran.</summary>
        static Vector3 ToWorld(Vector2 input)
        {
            Camera cam = Camera.main;
            Vector3 forward = cam ? Vector3.ProjectOnPlane(cam.transform.forward, Vector3.up) : Vector3.forward;
            if (forward.sqrMagnitude < 1e-4f)
                forward = Vector3.ProjectOnPlane(cam.transform.up, Vector3.up);
            forward.Normalize();
            Vector3 right = Vector3.Cross(Vector3.up, forward);
            return Vector3.ClampMagnitude(right * input.x + forward * input.y, 1f);
        }

        void AddKeys(string up, string down, string left, string right)
        {
            move.AddCompositeBinding("2DVector")
                .With("Up", "<Keyboard>/" + up)
                .With("Down", "<Keyboard>/" + down)
                .With("Left", "<Keyboard>/" + left)
                .With("Right", "<Keyboard>/" + right);
        }

        static InputAction Button(string name, params string[] bindings)
        {
            var action = new InputAction(name, InputActionType.Button);
            foreach (string binding in bindings)
                action.AddBinding(binding);
            action.Enable();
            return action;
        }
    }
}
