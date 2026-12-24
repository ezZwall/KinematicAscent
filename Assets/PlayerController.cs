using UnityEngine;
using UnityEngine.InputSystem;

public class PlayerController : MonoBehaviour {
    [Header("Kinematics (Matches A* Trajectory Solver)")]
    [SerializeField] private float moveSpeed = 5.0f;
    [SerializeField] private float jumpForce = 9.5f;       // Matches Astar.cs jumpVelocity (9.5)
    [SerializeField] private float smooth = 0.02f;         // Crisp horizontal acceleration (prevents jump lag)
    [SerializeField] private float jumpCutMultiplier = 0.45f;
    [SerializeField] private Rigidbody2D body;

    [Header("Ground Check")]
    [SerializeField] private Transform groundCheck;
    [SerializeField] private float GroundDist = 0.2f;
    [SerializeField] private LayerMask groundLayer;
    [SerializeField] private bool ground;

    private bool trackingJump = false;
    private float jumpStartY;
    private float jumpStartX;
    private float jumpPeakY;

    private MainController control;
    private Vector2 moveInput;
    private Vector2 targetVel;
    private Vector2 velRef;
    private bool right = true;

    void Awake() {
        if (body == null) {
            body = GetComponent<Rigidbody2D>();
        }
        body.freezeRotation = true;
        control = new MainController();
    }

    void OnEnable() {
        if (control == null) {
            control = new MainController();
        }
        control.Enable();
        control.Player.Jump.performed += OnJumpPerformed;
        control.Player.Jump.canceled += OnJumpCanceled;
    }

    void OnDisable() {
        if (control != null) {
            control.Player.Jump.performed -= OnJumpPerformed;
            control.Player.Jump.canceled -= OnJumpCanceled;
            control.Disable();
        }
    }

    void Update() {
        if (control == null) return;

        moveInput = control.Player.Move.ReadValue<Vector2>();
        HandleFlip();

        // Check ground via overlap circle or fallback to vertical velocity check
        if (groundCheck != null && groundLayer != 0) {
            ground = Physics2D.OverlapCircle(groundCheck.position, GroundDist, groundLayer);
        }
        else {
            // Robust fallback if groundCheck is unassigned in Inspector
            ground = Mathf.Abs(body.linearVelocityY) < 0.05f;
        }
    }

    void FixedUpdate() {
        if (body == null) return;

        targetVel = new Vector2(moveInput.x * moveSpeed, body.linearVelocityY);
        body.linearVelocity = Vector2.SmoothDamp(body.linearVelocity, targetVel, ref velRef, smooth);

        if (trackingJump) {
            if (transform.position.y > jumpPeakY) {
                jumpPeakY = transform.position.y;
            }

            if (body.linearVelocityY < 0f && transform.position.y <= jumpStartY + 0.05f) {
                trackingJump = false;
            }
        }
    }

    private void HandleFlip() {
        if (body == null) return;

        if (Mathf.Abs(body.linearVelocityX) > 0.1f) {
            bool moveRight = body.linearVelocityX > 0;
            if (moveRight != right) {
                Flip();
            }
        }
    }

    private void Flip() {
        right = !right;
        Vector3 scale = transform.localScale;
        scale.x *= -1;
        transform.localScale = scale;
    }

    private void OnJumpPerformed(InputAction.CallbackContext context) {
        if (body == null) return;

        if (ground) {
            ground = false;
            body.linearVelocityY = jumpForce;

            trackingJump = true;
            jumpStartY = transform.position.y;
            jumpStartX = transform.position.x;
            jumpPeakY = transform.position.y;
        }
    }

    private void OnJumpCanceled(InputAction.CallbackContext context) {
        if (body == null) return;

        // Cut upward momentum if jump key is released mid-rise
        if (body.linearVelocityY > 0f) {
            body.linearVelocityY *= jumpCutMultiplier;
        }
    }
}
